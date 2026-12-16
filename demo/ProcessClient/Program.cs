using System.Globalization;
using Camunda.Api;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture =
    CultureInfo.GetCultureInfo("cs-CZ");

const string tenant = "api-demo";
const string sandbox = "http://127.0.0.1:18080/engine-rest/";
Scenario[] scenarios =
[
    new("new", "prace_1", "prace_1.bpmn", "end_create_reg"),
    new("existing", "prace_1", "prace_1.bpmn", "end_reg"),
    new("approve", "order_approval", "order-approval.bpmn", "order_completed"),
    new("reject", "order_approval", "order-approval.bpmn", "order_rejected")
];
var choice = args.FirstOrDefault() ?? "all";
var selected = scenarios.Where(s => choice == "all" || s.Name == choice).ToArray();
if (args.Length > 1 || selected.Length == 0)
{
    Console.Error.WriteLine("Použití: dotnet run --project demo/ProcessClient -- [all|new|existing|approve|reject]");
    return 2;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
timeout.CancelAfter(TimeSpan.FromMinutes(2));
var ct = timeout.Token;
try
{
    var address = Environment.GetEnvironmentVariable("CAMUNDA_DEMO_URL") ?? sandbox;
    var url = new Uri(address);
    if (url.IsLoopback && url.Port == 8080)
        throw new ArgumentException("Pro ukázku zvolte testovací server mimo hlavní port 8080.");
    var prefix = url == new Uri(sandbox) ? "CAMUNDA_SANDBOX_" : "CAMUNDA_DEMO_";
    using var http = CamundaClient.CreateHttpClient(address, Environment.GetEnvironmentVariable(prefix + "USERNAME"),
        Environment.GetEnvironmentVariable(prefix + "PASSWORD"));
    IProcessClient api = new CamundaClient(http);
    Console.WriteLine($"Testovací Camunda {url.Host}:{url.Port}, tenant {tenant}. Externí služby jsou simulované.");
    var deployments = new Dictionary<string, string>();
    foreach (var model in selected.DistinctBy(s => s.Key))
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "models", model.File), ct);
        var resources = new Dictionary<string, byte[]> { [model.File] = bytes };
        var deployment = await api.DeployResourcesAsync("api-demo-" + model.Key, resources, tenant, ct);
        deployments.Add(model.Key, deployment.Id);
        Console.WriteLine($"Nasazení {model.File} s kontrolou duplicit.");
    }

    var definitions = await Pagination.ReadAllAsync((offset, size) => api.GetDefinitionsAsync(offset, size, ct));
    var models = definitions.Where(d => d.TenantId == tenant && deployments.GetValueOrDefault(d.Key) == d.DeploymentId)
        .ToDictionary(d => d.Key);
    foreach (var model in models.Values)
        Console.WriteLine($"Dostupný proces {model.Key} v{model.Version} ({model.Name})");
    foreach (var scenario in selected)
    {
        if (!models.TryGetValue(scenario.Key, out var model) || model.Suspended)
            throw new InvalidOperationException($"Proces {scenario.Key} není dostupný ke spuštění.");
        var instance = await api.StartByDefinitionAsync(model.Id, businessKey: "DEMO-" + Guid.NewGuid().ToString("N"), ct: ct);
        Console.WriteLine($"\n[{scenario.Name}] {model.Key} v{model.Version}, instance {instance.Id}");
        var result = await scenario.RunAsync(api, instance, ct);
        if (result != 0) return result;
    }
    Console.WriteLine($"Hotovo. Ověřených scénářů: {selected.Length}.");
    return 0;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine(stop.IsCancellationRequested ? "Ukončeno uživatelem." : "Vypršel časový limit.");
    return stop.IsCancellationRequested ? 130 : 1;
}
catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or
    FormatException or ArgumentException or System.Text.Json.JsonException or System.Xml.XmlException)
{
    var reason = ex switch
    {
        HttpRequestException { StatusCode: null } => "Testovací Camunda není dostupná. Zkontrolujte připojení a adresu serveru.",
        UriFormatException => "Proměnná CAMUNDA_DEMO_URL neobsahuje platnou adresu serveru.",
        FileNotFoundException file => $"Chybí soubor modelu {Path.GetFileName(file.FileName)}.",
        DirectoryNotFoundException => "Chybí adresář s modely BPMN.",
        System.Xml.XmlException xml => $"Neplatné XML modelu na řádku {xml.LineNumber}.",
        System.Text.Json.JsonException { Path: not null } json => $"Neplatná odpověď JSON v místě {json.Path}.",
        _ => ex.Message
    };
    Console.Error.WriteLine("Chyba ukázky: " + reason);
    return 1;
}
