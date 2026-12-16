using Camunda.Api;

namespace Bakalarka.ConsoleApp;

internal static class CamundaConnections
{
    public const string SandboxAddress = "http://127.0.0.1:18080/engine-rest/";
    public static string SandboxCockpitAddress(string definitionId) =>
        new Uri(new Uri(SandboxAddress), "/camunda/app/cockpit/default/").AbsoluteUri
        + "#/process-definition/" + Uri.EscapeDataString(definitionId) + "/runtime";

    public static string MainAddress => Environment.GetEnvironmentVariable("CAMUNDA_URL") ?? "http://localhost:8080/engine-rest/";

    public static void EnsureSeparate(string mainAddress)
    {
        var main = new Uri(mainAddress);
        var sandbox = new Uri(SandboxAddress);
        if (main.IsLoopback && main.Port == sandbox.Port)
            throw new InvalidOperationException("Hlavní a testovací Camunda musí používat oddělené servery. CAMUNDA_URL ukazuje na testovací port.");
    }

    public static HttpClient Create(string address)
    {
        var prefix = new Uri(address.TrimEnd('/') + "/") == new Uri(SandboxAddress) ? "CAMUNDA_SANDBOX_" : "CAMUNDA_";
        return CamundaClient.CreateHttpClient(address, Environment.GetEnvironmentVariable(prefix + "USERNAME"),
            Environment.GetEnvironmentVariable(prefix + "PASSWORD"));
    }
}
