namespace Camunda.Api;

public sealed partial class CamundaClient
{
    public Task<ProcessDefinition> GetDefinitionAsync(string definitionId, CancellationToken ct = default) =>
        SendAsync<ProcessDefinition>(HttpMethod.Get, $"process-definition/{E(definitionId)}", null, ct);

    public async Task<IReadOnlyList<ProcessDefinition>> GetVersionsAsync(string key, string? tenantId = null,
        int firstResult = 0, int maxResults = 100, CancellationToken ct = default)
    {
        var tenant = tenantId is null ? "withoutTenantId=true" : $"tenantIdIn={E(tenantId)}";
        return await SendAsync<ProcessDefinition[]>(HttpMethod.Get,
            $"process-definition?key={E(key)}&{tenant}&sortBy=version&sortOrder=desc&{Page(firstResult, maxResults)}", null, ct);
    }

    public async Task<BpmnModel> GetModelAsync(string definitionId, CancellationToken ct = default)
    {
        var definition = await GetDefinitionAsync(definitionId, ct);
        var xml = await GetBpmnAsync(definitionId, ct);
        return BpmnModel.Parse(xml.Bpmn20Xml, definition.Key);
    }

    public Task<UserTask> GetTaskAsync(string taskId, CancellationToken ct = default) =>
        SendAsync<UserTask>(HttpMethod.Get, $"task/{E(taskId)}", null, ct);

    public Task<ExternalTask> GetExternalTaskAsync(string taskId, CancellationToken ct = default) =>
        SendAsync<ExternalTask>(HttpMethod.Get, $"external-task/{E(taskId)}", null, ct);

    public Task<Variable> GetVariableAsync(string instanceId, string name, CancellationToken ct = default) =>
        SendAsync<Variable>(HttpMethod.Get,
            $"process-instance/{E(instanceId)}/variables/{E(name)}?deserializeValue=false", null, ct);

    public async Task<byte[]> GetVariableDataAsync(string instanceId, string name, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"process-instance/{E(instanceId)}/variables/{E(name)}/data", ct);
        await CheckAsync(response, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
}
