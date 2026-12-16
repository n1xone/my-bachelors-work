using System.Net;
using System.Text.Json.Serialization;

namespace Camunda.Api;

[JsonConverter(typeof(JsonStringEnumConverter<ProcessStatus>))]
public enum ProcessStatus { Active, Waiting, Suspended, Completed, Terminated, Unknown }

/// <summary>
/// Identita pro výběr úloh. LockedTask je výsledek úspěšného zamčení konkrétní práce.
/// Samotné ID pracovníka může zůstat u úlohy i během čekání na další pokus.
/// </summary>
public sealed record ProcessActor(string? WorkerId = null, string? UserId = null, ExternalTask? LockedTask = null);

[JsonConverter(typeof(JsonStringEnumConverter<ActionKind>))]
public enum ActionKind { SubmitForm, LockExternal, CompleteExternal, CorrelateMessage, SendSignal, TriggerReceiveTask }

/// <summary>
/// Kandidát pro konkrétní verzi a cíl. TargetId označuje úlohu, odběr události nebo execution.
/// Name obsahuje téma nebo název události. Před zápisem se znovu porovnají i údaje o zámku.
/// </summary>
public sealed record ProcessAction(ActionKind Kind, string InstanceId, string DefinitionId,
    string TargetId, string ActivityId, string? Name = null, string? ExecutionId = null,
    string? Assignee = null, string? WorkerId = null, string? LockExpirationTime = null,
    string? ActivityInstanceId = null);

[JsonConverter(typeof(JsonStringEnumConverter<ActionOutcome>))]
public enum ActionOutcome { Applied, Stale, Rejected, Unknown }

/// <summary>Applied znamená potvrzení zápisu enginem. Unknown nevylučuje provedení zápisu.</summary>
public sealed record ActionResult(ProcessAction Action, ActionOutcome Outcome,
    HttpStatusCode? StatusCode = null, string? Error = null, ExternalTask? LockedTask = null);

/// <summary>
/// Pozorované údaje dostupné přihlášenému klientovi. Po skončení je zdrojem pouze historie.
/// Čekání označuje viditelný bod čekání, i když jiná větev může postupovat.
/// </summary>
public sealed record ProcessState(string InstanceId, ProcessStatus Status)
{
    public ProcessInstance? Instance { get; init; }
    public HistoricProcess? History { get; init; }
    public ActivityInstance? ActivityTree { get; init; }
    public IReadOnlyList<UserTask> UserTasks { get; init; } = [];
    public IReadOnlyList<ExternalTask> ExternalTasks { get; init; } = [];
    public IReadOnlyList<EventSubscription> Subscriptions { get; init; } = [];
    public IReadOnlyList<Incident> Incidents { get; init; } = [];
    public IReadOnlyList<Job> Jobs { get; init; } = [];
    public IReadOnlyList<ProcessInstance> ChildInstances { get; init; } = [];
    public IReadOnlyDictionary<string, Variable>? Variables { get; init; }
    public BpmnModel? Model { get; init; }
    public IReadOnlyList<ProcessAction> CandidateActions { get; init; } = [];
}
