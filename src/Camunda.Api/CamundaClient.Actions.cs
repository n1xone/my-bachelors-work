using System.Net;

namespace Camunda.Api;

public sealed partial class CamundaClient
{
    public async Task<ActionResult> ExecuteActionAsync(ProcessAction action,
        IReadOnlyDictionary<string, Variable>? variables = null, ProcessActor? actor = null,
        long lockDuration = 30000, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!Enum.IsDefined(action.Kind))
            return new(action, ActionOutcome.Rejected, Error: "Nepodporovaná akce.");
        if (action.Kind == ActionKind.LockExternal)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(actor?.WorkerId);
            ArgumentOutOfRangeException.ThrowIfLessThan(lockDuration, 1);
            if (variables?.Count > 0) throw new ArgumentException("Při zamykání nelze zapisovat proměnné.", nameof(variables));
        }

        // Předběžná kontrola omezuje práci se zastaralým pozorováním. O zápisu rozhodne až engine.
        ProcessState current;
        try { current = await GetStateAsync(action.InstanceId, actor, includeDetails: false, ct); }
        catch (CamundaException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return new(action, ActionOutcome.Stale, ex.StatusCode, ex.ResponseBody);
        }
        if (!current.CandidateActions.Contains(action))
            return new(action, ActionOutcome.Stale, Error: "Akce už neodpovídá pozorovanému stavu.");

        try
        {
            switch (action.Kind)
            {
                case ActionKind.SubmitForm:
                    await SubmitTaskFormAsync(action.TargetId, variables ?? new Dictionary<string, Variable>(), ct);
                    break;
                case ActionKind.LockExternal:
                    await LockExternalTaskAsync(action.TargetId, actor!.WorkerId!, lockDuration, ct);
                    return await ConfirmLockAsync(action, actor.WorkerId!, ct);
                case ActionKind.CompleteExternal:
                    await CompleteExternalTaskAsync(action.TargetId, actor!.WorkerId!, variables, ct);
                    break;
                case ActionKind.CorrelateMessage:
                    await CorrelateMessageAsync(action.Name!, action.InstanceId, variables, ct);
                    break;
                case ActionKind.SendSignal:
                    await SendSignalAsync(action.Name!, action.ExecutionId!, variables, ct);
                    break;
                case ActionKind.TriggerReceiveTask:
                    await TriggerExecutionAsync(action.TargetId, variables, ct);
                    break;
                default:
                    return new(action, ActionOutcome.Rejected, Error: "Nepodporovaná akce.");
            }
            return new(action, ActionOutcome.Applied);
        }
        catch (CamundaException ex)
        {
            var outcome = ex.StatusCode switch
            {
                HttpStatusCode.Conflict or HttpStatusCode.NotFound => ActionOutcome.Stale,
                HttpStatusCode.RequestTimeout => ActionOutcome.Unknown,
                >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError => ActionOutcome.Rejected,
                _ => ActionOutcome.Unknown
            };
            return new(action, outcome, ex.StatusCode, ex.ResponseBody);
        }
        catch (HttpRequestException ex)
        {
            return new(action, ActionOutcome.Unknown, ex.StatusCode, ex.Message);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(action, ActionOutcome.Unknown, Error: "Vypršel čas zápisu.");
        }
    }

    private async Task<ActionResult> ConfirmLockAsync(ProcessAction action, string workerId, CancellationToken ct)
    {
        // Zápis už byl potvrzen. Odmítnutí následného čtení není odmítnutím zápisu.
        try
        {
            var locked = await GetExternalTaskAsync(action.TargetId, ct);
            if (locked.WorkerId != workerId || IsLocked(locked) != true)
                return new(action, ActionOutcome.Stale, Error: "Zámek již není platný.");
            return new(action, ActionOutcome.Applied, LockedTask: locked);
        }
        catch (CamundaException ex)
        {
            return new(action, ActionOutcome.Unknown, ex.StatusCode, ex.ResponseBody);
        }
        catch (System.Text.Json.JsonException ex)
        {
            return new(action, ActionOutcome.Unknown, Error: ex.Message);
        }
    }

    public async Task<IReadOnlyDictionary<string, Variable>> GetExternalTaskVariablesAsync(
        string taskId, string workerId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workerId);
        var task = await GetExternalTaskAsync(taskId, ct);
        if (task.WorkerId != workerId || IsLocked(task) != true)
            throw new InvalidOperationException("Pracovník nemá platný zámek úlohy.");
        return await ReadScopedVariablesAsync(task, ct);
    }

    private async Task<Dictionary<string, Variable>> ReadScopedVariablesAsync(ExternalTask task, CancellationToken ct)
    {
        var variables = await GetVariablesAsync(task.ProcessInstanceId, ct);
        if (task.ExecutionId is null) return variables;

        string[]? FindScopes(ActivityInstance node, string[] parents)
        {
            var scopes = parents.Concat(node.ExecutionIds ?? []).Distinct().ToArray();
            if ((node.ExecutionIds ?? []).Contains(task.ExecutionId)) return scopes;
            foreach (var child in node.ChildActivityInstances)
            {
                var found = FindScopes(child, scopes);
                if (found is not null) return found;
            }
            return null;
        }
        var tree = await GetActivitiesAsync(task.ProcessInstanceId, ct);
        var scopes = FindScopes(tree, []) ?? [task.ExecutionId];
        foreach (var scope in scopes.Where(id => id != task.ProcessInstanceId))
        {
            var local = await SendAsync<Dictionary<string, Variable>>(HttpMethod.Get,
                $"execution/{E(scope)}/localVariables?deserializeValues=false", null, ct);
            foreach (var pair in local) variables[pair.Key] = pair.Value;
        }
        return variables;
    }
}
