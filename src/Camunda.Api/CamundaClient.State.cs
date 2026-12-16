using System.Globalization;
using System.Net;

namespace Camunda.Api;

public sealed partial class CamundaClient
{
    public async Task<ProcessState> GetStateAsync(string instanceId, ProcessActor? actor = null,
        bool includeDetails = true, CancellationToken ct = default)
    {
        // Přechod do historie nebo migrace mohou nastat i během čtení. Opakujeme pouze čtení.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            ProcessInstance instance;
            try { instance = await GetInstanceAsync(instanceId, ct); }
            catch (CamundaException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                var history = await GetHistoryAsync(instanceId, ct);
                var outcome = history.EndTime is null ? ProcessStatus.Unknown : history.State switch
                {
                    "COMPLETED" => ProcessStatus.Completed,
                    "EXTERNALLY_TERMINATED" or "INTERNALLY_TERMINATED" => ProcessStatus.Terminated,
                    _ => ProcessStatus.Unknown
                };
                return new(instanceId, outcome) { History = history };
            }

            try
            {
                var state = await ReadRuntimeAsync(instance, includeDetails, ct);
                var current = await GetInstanceAsync(instanceId, ct);
                if (current.DefinitionId != instance.DefinitionId || current.Suspended != instance.Suspended)
                    continue;
                if (current.Suspended || current.Ended) return state;

                var receive = ReceiveTasks(state.ActivityTree!).ToArray();
                var waiting = state.UserTasks.Count > 0 || state.ExternalTasks.Count > 0 ||
                    state.Subscriptions.Count > 0 || state.ChildInstances.Count > 0 ||
                    state.Jobs.Any(j => j.DueDate != null) || receive.Length > 0;
                return state with
                {
                    Status = waiting ? ProcessStatus.Waiting : ProcessStatus.Active,
                    CandidateActions = Candidates(state, receive, actor).ToArray()
                };
            }
            catch (CamundaException ex) when (attempt == 0 && ex.StatusCode == HttpStatusCode.NotFound)
            {
                continue;
            }
        }
        throw new InvalidOperationException("Během čtení se opakovaně změnil stav instance. Načtěte stav znovu.");
    }

    private async Task<ProcessState> ReadRuntimeAsync(ProcessInstance instance, bool details, CancellationToken ct)
    {
        var id = instance.Id;
        var status = instance.Ended ? ProcessStatus.Unknown :
            instance.Suspended ? ProcessStatus.Suspended : ProcessStatus.Active;
        return new(id, status)
        {
            Instance = instance,
            ActivityTree = await GetActivitiesAsync(id, ct),
            UserTasks = await Pagination.ReadAllAsync((o, n) => GetTasksAsync(id, o, n, ct)),
            ExternalTasks = await Pagination.ReadAllAsync((o, n) => GetExternalTasksAsync(id, o, n, ct)),
            Subscriptions = await Pagination.ReadAllAsync((o, n) => GetSubscriptionsAsync(id, o, n, ct)),
            Incidents = await Pagination.ReadAllAsync((o, n) => GetIncidentsAsync(id, o, n, ct)),
            Jobs = await Pagination.ReadAllAsync((o, n) => GetJobsAsync(id, o, n, ct)),
            ChildInstances = await Pagination.ReadAllAsync((o, n) => GetChildInstancesAsync(id, o, n, ct)),
            Variables = details ? await GetVariablesAsync(id, ct) : null,
            Model = details ? await GetModelAsync(instance.DefinitionId, ct) : null
        };
    }

    private static IEnumerable<ActivityInstance> ReceiveTasks(ActivityInstance node)
    {
        if (node.ActivityType == "receiveTask") yield return node;
        foreach (var child in node.ChildActivityInstances)
            foreach (var task in ReceiveTasks(child))
                yield return task;
    }

    private static IEnumerable<ProcessAction> Candidates(ProcessState state,
        ActivityInstance[] receive, ProcessActor? actor)
    {
        var id = state.InstanceId;
        var definition = state.Instance!.DefinitionId;
        foreach (var task in state.UserTasks)
        {
            if (task.Suspended || task.ProcessInstanceId != id ||
                string.Equals(task.DelegationState, "PENDING", StringComparison.OrdinalIgnoreCase) ||
                task.Assignee != null && task.Assignee != actor?.UserId) continue;
            yield return new(ActionKind.SubmitForm, id, definition, task.Id, task.TaskDefinitionKey, Assignee: task.Assignee);
        }

        foreach (var task in state.ExternalTasks)
        {
            if (task.ProcessInstanceId != id || task.Suspended || task.Retries <= 0) continue;
            var locked = IsLocked(task);
            if (locked is null) continue;
            if (locked.Value && !HoldsLock(actor, task)) continue;
            yield return new(locked.Value ? ActionKind.CompleteExternal : ActionKind.LockExternal,
                id, definition, task.Id, task.ActivityId, task.TopicName, task.ExecutionId,
                WorkerId: locked.Value ? task.WorkerId : null, LockExpirationTime: task.LockExpirationTime);
        }

        foreach (var subscription in state.Subscriptions)
        {
            if (string.IsNullOrWhiteSpace(subscription.EventName)) continue;
            if (subscription.EventType == "message")
            {
                // Korelace je adresována jménem a instancí, nikoli ID jednotlivého odběru.
                if (state.Subscriptions.Count(s => s.EventType == "message" && s.EventName == subscription.EventName) != 1)
                    continue;
                yield return new(ActionKind.CorrelateMessage, id, definition, subscription.Id,
                    subscription.ActivityId, subscription.EventName, subscription.ExecutionId);
            }
            else if (subscription.EventType == "signal" && !string.IsNullOrWhiteSpace(subscription.ExecutionId))
                yield return new(ActionKind.SendSignal, id, definition, subscription.Id,
                    subscription.ActivityId, subscription.EventName, subscription.ExecutionId);
        }

        foreach (var task in receive)
            foreach (var executionId in task.ExecutionIds ?? [])
                if (!state.Subscriptions.Any(s => s.ExecutionId == executionId && s.EventType == "message"))
                    yield return new(ActionKind.TriggerReceiveTask, id, definition, executionId, task.ActivityId,
                        ActivityInstanceId: task.Id);
    }

    private static bool HoldsLock(ProcessActor? actor, ExternalTask task) =>
        actor?.LockedTask is { } held && !string.IsNullOrWhiteSpace(actor.WorkerId) &&
        task.WorkerId == actor.WorkerId && held.WorkerId == actor.WorkerId && held.Id == task.Id &&
        held.LockExpirationTime == task.LockExpirationTime && held.Retries == task.Retries;

    // WorkerId může zůstat vyplněné i po vypršení zámku. Neznámý formát časového údaje není volný zámek.
    private static bool? IsLocked(ExternalTask task)
    {
        var time = task.LockExpirationTime;
        if (time is null) return false;
        if (time.Length >= 5 && time[^5] is '+' or '-') time = time.Insert(time.Length - 2, ":");
        return DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)
            ? end > DateTimeOffset.UtcNow : null;
    }
}
