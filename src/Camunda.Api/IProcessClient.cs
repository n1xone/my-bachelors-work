namespace Camunda.Api;

/// <summary>Rozšíření původního kontraktu pro pozorování procesů a řízení podle jejich stavu.</summary>
public interface IProcessClient : ICamundaClient
{
    /// <summary>Načte jednu konkrétní verzi podle ID definice.</summary>
    Task<ProcessDefinition> GetDefinitionAsync(string definitionId, CancellationToken ct = default);

    /// <summary>Verze daného klíče, od nejnovější. Bez tenantId vybírá pouze definice bez tenantu.</summary>
    Task<IReadOnlyList<ProcessDefinition>> GetVersionsAsync(string key, string? tenantId = null,
        int firstResult = 0, int maxResults = 100, CancellationToken ct = default);

    /// <summary>Vrátí prvky a formuláře vybraného procesu i v nasazení s více procesy.</summary>
    Task<BpmnModel> GetModelAsync(string definitionId, CancellationToken ct = default);

    /// <summary>Detail uživatelské úlohy včetně přiřazení a odkazu na formulář.</summary>
    Task<UserTask> GetTaskAsync(string taskId, CancellationToken ct = default);

    /// <summary>Detail externí úlohy včetně pokusů a konce zámku.</summary>
    Task<ExternalTask> GetExternalTaskAsync(string taskId, CancellationToken ct = default);

    /// <summary>Proměnné viditelné ve větvi externí úlohy zamčené daným pracovníkem.</summary>
    Task<IReadOnlyDictionary<string, Variable>> GetExternalTaskVariablesAsync(
        string taskId, string workerId, CancellationToken ct = default);

    /// <summary>Typovaná proměnná bez deserializace objektu na serveru.</summary>
    Task<Variable> GetVariableAsync(string instanceId, string name, CancellationToken ct = default);

    /// <summary>Skutečný obsah binární proměnné typu File nebo Bytes.</summary>
    Task<byte[]> GetVariableDataAsync(string instanceId, string name, CancellationToken ct = default);

    /// <summary>
    /// Pozorování jedné instance. includeDetails přidá model a běhové proměnné.
    /// Dotazy nejsou atomické. Pokud instanci nenajde ani historie, předá chybu Camundy.
    /// </summary>
    Task<ProcessState> GetStateAsync(string instanceId, ProcessActor? actor = null,
        bool includeDetails = true, CancellationToken ct = default);

    /// <summary>
    /// Znovu ověří kandidáta a pokusí se o jediný zápis. Při neurčitém výsledku ověřte stav.
    /// Oprávnění vyhodnocuje engine podle přihlášení klienta.
    /// </summary>
    Task<ActionResult> ExecuteActionAsync(ProcessAction action,
        IReadOnlyDictionary<string, Variable>? variables = null, ProcessActor? actor = null,
        long lockDuration = 30000, CancellationToken ct = default);
}
