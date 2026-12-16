using System.Net;
using System.Text;
using System.Text.Json;
using Camunda.Api;
using Bakalarka.ConsoleApp;

var count = 0;
void Check(bool condition, string message)
{
    if (!condition)
        throw new Exception("CHYBA: " + message);
    count++;
    Console.WriteLine("ÚSPĚCH: " + message);
}

async Task Throws<T>(Func<Task> operation, string message) where T : Exception
{
    try
    {
        await operation();
    }
    catch (T) { Check(true, message); return; }
    throw new Exception("CHYBA: " + message);
}

var sandboxCockpit = new Uri(CamundaConnections.SandboxCockpitAddress("order:2:id /?#"));
Check(sandboxCockpit.IsLoopback && sandboxCockpit.Port == 18080, "Cockpit testovací Camundy používá oddělený místní port");
Check(sandboxCockpit.AbsolutePath == "/camunda/app/cockpit/default/"
    && sandboxCockpit.Fragment == "#/process-definition/order%3A2%3Aid%20%2F%3F%23/runtime",
    "Odkaz Cockpitu míří na přesnou definici s bezpečně zakódovaným ID");

var startupOutput = new StringWriter();
var startupUi = new Terminal(new StringReader(""), startupOutput);
var starts = 0;
await SandboxEngine.EnsureReadyAsync(() => Task.FromResult(true), () => { starts++; return Task.CompletedTask; }, startupUi, default);
Check(starts == 0, "Běžící testovací Camunda se použije bez spouštění Dockeru");
var probes = 0;
await SandboxEngine.EnsureReadyAsync(() => Task.FromResult(++probes >= 3), () => { starts++; return Task.CompletedTask; }, startupUi, default, interval: TimeSpan.Zero);
Check(starts == 1 && probes == 3, "Testovací Camunda se spustí jednou a čeká se na její připravenost");
await Throws<InvalidOperationException>(() => SandboxEngine.EnsureReadyAsync(() => Task.FromResult(false), () => Task.CompletedTask,
    startupUi, default, attempts: 2, interval: TimeSpan.Zero), "Vypršení čekání na Camundu zabrání pokračování");
await Throws<InvalidOperationException>(() => SandboxEngine.EnsureReadyAsync(() => Task.FromResult(false),
    () => throw new InvalidOperationException("Docker selhal"), startupUi, default), "Chyba Dockeru zabrání pokračování");
using (var startupCancellation = new CancellationTokenSource())
{
    startupCancellation.Cancel();
    await Throws<OperationCanceledException>(() => SandboxEngine.EnsureReadyAsync(() => Task.FromResult(false),
        () => throw new Exception("Nesmí se spustit"), startupUi, startupCancellation.Token), "Zrušená akce nespustí Docker");
}

var handler = new Stub();
using var http = new HttpClient(handler) { BaseAddress = new Uri("http://engine.test/engine-rest/") };
IProcessClient api = new CamundaClient(http);
handler.Response = """{"id":"p1","definitionId":"arbitrary:1:1","businessKey":"business","ended":false,"suspended":false}""";
await api.StartAsync("arbitrary key +&", new Dictionary<string, Variable>
{
    ["flag"] = Variable.Boolean(true),
    ["count"] = Variable.Integer(7),
    ["nothing"] = Variable.Null(),
    ["text"] = Variable.String("a<&\""),
    ["large"] = Variable.Long(9007199254740993)
}, "business");
Check(handler.Uri!.AbsolutePath == "/engine-rest/process-definition/key/arbitrary%20key%20%2B%26/start", "Libovolný klíč procesu je bezpečně zakódován");
using (var body = JsonDocument.Parse(handler.Body!))
{
    var variables = body.RootElement.GetProperty("variables");
    Check(variables.GetProperty("flag").GetProperty("value").GetBoolean(), "Boolean se přenáší jako logická hodnota JSON");
    Check(variables.GetProperty("count").GetProperty("value").GetInt32() == 7, "Integer se přenáší jako číslo JSON");
    Check(variables.GetProperty("nothing").GetProperty("value").ValueKind == JsonValueKind.Null, "Výslovná hodnota null zůstává zachována při serializaci");
    Check(variables.GetProperty("large").GetProperty("value").GetInt64() == 9007199254740993, "Long zachovává přesnost");
}
handler.Response = """{"object":{"type":"Object","value":"{\"x\":1}","valueInfo":{"objectTypeName":"java.util.HashMap","serializationDataFormat":"application/json"}}}""";
var values = await api.GetVariablesAsync("p1");
Check(handler.Uri!.Query.Contains("deserializeValues=false"), "Deserializace objektů na serveru je vypnuta");
Check(values["object"].ValueInfo!["serializationDataFormat"].GetString() == "application/json", "Metadata objektu jsou zachována");
handler.Status = HttpStatusCode.NoContent;
await api.CompleteTaskAsync("task-1", values);
Check(handler.Method == HttpMethod.Post && handler.Uri!.AbsolutePath.EndsWith("task/task-1/complete"), "Dokončení s odpovědí 204 je přijato");
await api.CorrelateMessageAsync("any_message", "p1");
using (var body = JsonDocument.Parse(handler.Body!))
    Check(body.RootElement.GetProperty("processInstanceId").GetString() == "p1", "Korelace zprávy je omezena na instanci");
await api.SetVariablesAsync("p1", values);
Check(handler.Body!.Contains("modifications"), "Aktualizace proměnných používá obálku modifications");
handler.Status = HttpStatusCode.OK;
handler.Response = "[]";
await api.FetchAndLockAsync("worker-A", [new("topic arbitrary", 12345)], 3);
using (var body = JsonDocument.Parse(handler.Body!))
{
    var topic = body.RootElement.GetProperty("topics")[0];
    Check(!topic.TryGetProperty("processInstanceId", out _) && topic.GetProperty("lockDuration").GetInt64() == 12345,
        "Obecný odběr používá podporované parametry tématu");
}

await api.GetDefinitionsAsync(100, 25);
Check(handler.Uri!.Query.Contains("firstResult=100&maxResults=25"), "Parametry stránkování jsou předány Camundě");
await api.DeleteDeploymentAsync("deployment /1");
Check(handler.Method == HttpMethod.Delete && handler.Uri!.AbsolutePath.EndsWith("/deployment/deployment%20%2F1") && handler.Uri.Query == "?cascade=false",
    "Odstranění nasazení bezpečně kóduje ID a nepoužívá kaskádu");
await Throws<ArgumentOutOfRangeException>(() => api.GetDefinitionsAsync(-1), "Záporný posun je odmítnut");
await Throws<ArgumentException>(() => api.FetchAndLockAsync("w", []), "Prázdný seznam témat je odmítnut");
handler.Status = HttpStatusCode.InternalServerError;
handler.Response = """{"type":"ProcessEngineException","message":"neplatný výraz"}""";
var before = handler.Calls;

try
{
    await api.StartAsync("bad");
    throw new Exception("Očekávaná chyba Camundy nenastala");
}
catch (CamundaException ex)
{
    Check(ex.StatusCode == HttpStatusCode.InternalServerError && ex.ResponseBody.Contains("neplatný výraz"), "Stav a podrobnosti chyby Camundy jsou zachovány");
}
Check(handler.Calls == before + 1, "Zápis se automaticky neopakuje");
handler.Status = HttpStatusCode.NotFound;
await Throws<CamundaException>(() => api.GetInstanceAsync("missing"), "Odpověď 404 se nevydává za dokončený proces");
handler.Status = HttpStatusCode.OK;
handler.Response = """{"id":"d1","name":"test","deployedProcessDefinitions":{}}""";
using var bpmn = new MemoryStream(Encoding.UTF8.GetBytes("<definitions />"));
await api.DeployAsync("test", bpmn, "test.bpmn");
Check(handler.ContentType!.StartsWith("multipart/form-data") && handler.Body!.Contains("test.bpmn") && handler.Body.Contains("<definitions />"), "Nasazení je multipart s původním BPMN");
Check(handler.Body.Contains("enable-duplicate-filtering") && handler.Body.Contains("true"), "Nasazení zapíná filtrování duplicit");
Check(bpmn.CanRead, "Nasazení nezavírá proud vlastněný volajícím");
using var cts = new CancellationTokenSource();
cts.Cancel();
await Throws<OperationCanceledException>(() => api.GetDefinitionsAsync(ct: cts.Token), "Zrušení se předává dále");
using var invalidHttp = new HttpClient { BaseAddress = new Uri("http://engine.test/engine-rest") };

try
{
    _ = new CamundaClient(invalidHttp);
    throw new Exception("Byla přijata neplatná adresa");
}
catch (ArgumentException) { Check(true, "Chybějící koncové lomítko je odmítnuto"); }
handler.Status = HttpStatusCode.NoContent;
await api.ClaimTaskAsync("t1", "demo");
Check(handler.Uri!.AbsolutePath.EndsWith("/task/t1/claim") && handler.Body!.Contains("demo"), "Převzetí úlohy používá vybraného uživatele");
await api.UnclaimTaskAsync("t1");
Check(handler.Uri!.AbsolutePath.EndsWith("/task/t1/unclaim"), "Koncový bod pro uvolnění úlohy");
await api.SubmitTaskFormAsync("t1", new Dictionary<string, Variable> { ["approved"] = Variable.Boolean(false) });
Check(handler.Uri!.AbsolutePath.EndsWith("/submit-form") && handler.Body!.Contains("false"), "Odeslání formuláře zachovává false a validaci Camundy");
await api.LockExternalTaskAsync("exact-task", "worker", 30000);
Check(handler.Uri!.AbsolutePath.EndsWith("external-task/exact-task/lock"), "Ruční operace zamyká přesně vybranou externí úlohu");
await api.SetExternalTaskRetriesAsync("t1", 3);
Check(handler.Method == HttpMethod.Put && handler.Uri!.AbsolutePath.EndsWith("/external-task/t1/retries"), "Koncový bod pro opakování externí úlohy");
await api.SetJobRetriesAsync("j1", 3);
Check(handler.Method == HttpMethod.Put && handler.Uri!.AbsolutePath.EndsWith("/job/j1/retries"), "Koncový bod pro opakování úlohy enginu");
await api.SendSignalAsync("ready", "e1");
Check(handler.Body!.Contains("executionId") && handler.Body.Contains("e1"), "Signál je omezen na větev procesu, nejde o hromadné vysílání");
handler.Status = HttpStatusCode.OK;
handler.Response = "[]";
await api.GetChildInstancesAsync("parent");
Check(handler.Uri!.Query.Contains("superProcessInstance=parent"), "Dotaz na podprocesy používá filtr rodiče");
handler.Response = """[{"id":"execution-1","processInstanceId":"p1","ended":false}]""";
handler.Responses["/engine-rest/process-instance/p1/activity-instances"] = """{"id":"p1","activityId":"process","activityType":"processDefinition","executionIds":["execution-1"],"childTransitionInstances":[],"childActivityInstances":[{"id":"activity-1","activityId":"wait_for_message","activityType":"receiveTask","executionIds":["execution-1"],"childActivityInstances":[],"childTransitionInstances":[]}]}""";
var executions = await api.GetExecutionsAsync("p1");
Check(executions.Single().ActivityId == "wait_for_message", "ID aktivity větve je dostupné pro výběr přijímací úlohy");
handler.Response = """{"id":"p1","definitionId":"model:2:1"}""";
await api.StartByDefinitionAsync("model:2:1");
Check(handler.Uri!.AbsolutePath.Contains("process-definition/model%3A2%3A1/start"), "Spouští se přesná vybraná verze");
Check(VariableEditor.Parse("ne", "Boolean").Value.GetBoolean() == false, "Český vstup logické hodnoty");
Check(VariableEditor.Parse("42", "Integer").Value.GetInt32() == 42, "Typovaný celočíselný vstup");
Check(VariableEditor.Parse("2000-01-01", "Date").Value.GetString() == "2000-01-01T00:00:00.000+0000", "Formát data pro přenos do Camundy");
Check(VariableEditor.Parse("27.07.2006", "Date").Value.GetString() == "2006-07-27T00:00:00.000+0000", "Český vstup data");
Check(VariableEditor.Parse("7.7.2006", "Date").Value.GetString() == "2006-07-07T00:00:00.000+0000", "České datum bez úvodních nul");
Check(VariableEditor.Parse("2000-01-01T00:00:00.000+0000", "Date").Value.GetString()!.EndsWith("+0000"), "Existující datum lze upravit");
Check(VariableEditor.Parse("1,5", "Double").Value.GetDouble() == 1.5, "Desetinná čárka zachovává hodnotu");
await Throws<FormatException>(() => Task.FromResult(VariableEditor.Parse("1,2.3", "Double")), "Smíšené oddělovače jsou odmítnuty");
var multiForm = """<definitions xmlns="http://www.omg.org/spec/BPMN/20100524/MODEL" xmlns:c="http://camunda.org/schema/1.0/bpmn"><process id="a"><startEvent id="sa"><extensionElements><c:formData><c:formField id="A" type="string"/></c:formData></extensionElements></startEvent></process><process id="b"><startEvent id="sb"><extensionElements><c:formData><c:formField id="B" type="string"/></c:formData></extensionElements></startEvent></process></definitions>""";
Check(VariableEditor.ReadBpmnFields(multiForm, null, "b").Single().Name == "B", "Startovní formulář patří vybranému procesu balíčku");
var nestedStart = multiForm.Replace("<startEvent id=\"sb\">", "<subProcess id=\"nested\"><startEvent id=\"inner\"/></subProcess><startEvent id=\"sb\">");
Check(VariableEditor.ReadBpmnFields(nestedStart, null, "b").Single().Name == "B", "Vnořený start nepřebírá formulář nadřazeného procesu");
var form = VariableEditor.ReadBpmnFields("""<definitions xmlns="http://www.omg.org/spec/BPMN/20100524/MODEL" xmlns:c="http://camunda.org/schema/1.0/bpmn"><process id="p"><userTask id="t"><extensionElements><c:formData><c:formField id="approved" label="Schválit" type="boolean" defaultValue="true" /></c:formData></extensionElements></userTask></process></definitions>""", "t");
Check(form.Single().Type == "boolean" && form.Single().Default == "true", "Metadata formuláře se čtou bez kódu specifického pro model");
var terminal = new Terminal(new StringReader("wrong\n2\n"), new StringWriter());
Check(await terminal.Menu(["A", "B"], default) == 2, "Neplatný vstup neopustí nabídku");
var fileVariable = Variable.File([1, 2, 3], "invoice.pdf", "application/pdf");
Check(fileVariable.Type == "File" && fileVariable.Value.GetString() == "AQID" && fileVariable.ValueInfo!["filename"].GetString() == "invoice.pdf", "Souborová proměnná zachovává obsah base64 i název souboru");
Check(VariableEditor.Display(fileVariable) == "Soubor: invoice.pdf", "Zobrazení souboru používá jeho název");
Check(VariableEditor.Display(fileVariable with { ValueInfo = new() }) == "Soubor: —", "Zobrazení souboru zvládá chybějící název");
Check(VariableEditor.Display(fileVariable with { ValueInfo = null }) == "Soubor: —", "Zobrazení souboru zvládá chybějící metadata");
Check(VariableEditor.Parse("{\"x\":1}", "Json").Value.GetString() == "{\"x\":1}", "Proměnná JSON zachovává serializovaný obsah");
await Throws<JsonException>(() => Task.FromResult(VariableEditor.Parse("{broken", "Json")), "Neplatný JSON je odmítnut");

var tempRoot = Path.Combine(Path.GetTempPath(), "bpmn-editor-discovery-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(Path.Combine(tempRoot, "models"));
Directory.CreateDirectory(Path.Combine(tempRoot, ".sandbox-models"));
Directory.CreateDirectory(Path.Combine(tempRoot, "IntegratedVisualizer", "Utility", "diagrams", "tests"));
Directory.CreateDirectory(Path.Combine(tempRoot, ".sandbox-models", "IntegratedVisualizer", "Utility", "diagrams"));
var sourceModel = Path.Combine(tempRoot, "models", "alpha.bpmn");
var sandboxModel = Path.Combine(tempRoot, ".sandbox-models", "beta.bpmn");
var legacyCopy = Path.Combine(tempRoot, ".sandbox-models", "alpha.bpmn");
var userDiagram = Path.Combine(tempRoot, "IntegratedVisualizer", "Utility", "diagrams", "registration.bpmn");
var userDiagramCopy = Path.Combine(tempRoot, ".sandbox-models", "IntegratedVisualizer", "Utility", "diagrams", "registration.bpmn");
var fixtureDiagram = Path.Combine(tempRoot, "IntegratedVisualizer", "Utility", "diagrams", "tests", "fixture.bpmn");
await File.WriteAllTextAsync(sourceModel, "<definitions />");
await File.WriteAllTextAsync(sandboxModel, "<definitions />");
await File.WriteAllTextAsync(legacyCopy, "<definitions />");
await File.WriteAllTextAsync(userDiagram, "<definitions />");
await File.WriteAllTextAsync(userDiagramCopy, "<definitions />");
await File.WriteAllTextAsync(fixtureDiagram, "<definitions />");
var discovered = BpmnEditorHost.DiscoverModelFiles(tempRoot);
Check(discovered.Contains(sourceModel) && !discovered.Contains(legacyCopy) && discovered.Contains(sandboxModel), "Katalog slučuje nezměněné starší kopie a zachovává samostatné koncepty");
Check(discovered.Contains(userDiagram) && !discovered.Contains(userDiagramCopy) && !discovered.Contains(fixtureDiagram), "Uživatelské diagramy se zobrazují jednou a vnořené testovací vzory zůstávají skryté");
var editorCloseSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
using (BpmnEditorHost.RouteCtrlCToEditor(editorCloseSignal))
    Check(BpmnEditorHost.TryHandleEditorCtrlC() && editorCloseSignal.Task.IsCompleted, "Ctrl+C v otevřeném editoru vyvolá jeho zavření");
Check(!BpmnEditorHost.TryHandleEditorCtrlC(), "Mimo editor Ctrl+C ukončuje aplikaci");
var sandboxPath = BpmnEditorHost.GetSandboxCopyPath(sourceModel, tempRoot);
Check(Path.GetDirectoryName(sandboxPath) == Path.Combine(tempRoot, ".sandbox-models", "models") && Path.GetFileName(sandboxPath) == "alpha.bpmn", "Zdrojové modely se kopírují do oddělené testovací složky");
var userSandboxPath = BpmnEditorHost.GetSandboxCopyPath(userDiagram, tempRoot);
Check(userSandboxPath.StartsWith(Path.Combine(tempRoot, ".sandbox-models", "IntegratedVisualizer"), StringComparison.Ordinal), "Uživatelské diagramy zachovávají relativní cestu v testovací složce");
var editableDiagram = BpmnEditorHost.ResolveEditableModelPath("IntegratedVisualizer/Utility/diagrams/registration.bpmn", tempRoot);
await File.WriteAllTextAsync(editableDiagram, "<definitions id=\"edited\" />");
Check(await File.ReadAllTextAsync(userDiagram) == "<definitions />", "Úprava diagramu nemění zdrojový soubor projektu");
Directory.Delete(tempRoot, recursive: true);

var source = Enumerable.Range(0, 205).ToArray();
var offsets = new List<int>();
var collected = await Pagination.ReadAllAsync<int>((offset, limit) =>
{
    offsets.Add(offset);

    return Task.FromResult<IReadOnlyList<int>>(source.Skip(offset).Take(limit).ToArray());
});
Check(collected.SequenceEqual(source) && offsets.SequenceEqual([0, 100, 200]), "Stránkování čte plné i neúplné stránky bez ztráty položek");
var empty = await Pagination.ReadAllAsync<int>((offset, limit) => Task.FromResult<IReadOnlyList<int>>([]));
Check(empty.Count == 0, "Stránkování přijímá prázdný výsledek");
await Throws<HttpRequestException>(() => Pagination.ReadAllAsync<int>((offset, limit) => throw new HttpRequestException("offline")), "Stránkování předává chybu požadavku");
var importRoot = Path.Combine(Path.GetTempPath(), "sandbox-import-" + Guid.NewGuid().ToString("N"));
try
{
    using var sourceHandler = new ImportStub();
    using var sourceHttp = new HttpClient(sourceHandler) { BaseAddress = new Uri("http://source.test/engine-rest/") };
    var sourceClient = new CamundaClient(sourceHttp);
    var definition = new ProcessDefinition("../../prace:14", "prace_1", "Registrace uživatele", 14, "deployment", false, "tenant-a", "folder/registration.bpmn");
    var draft = await SandboxWorkspace.ImportAsync(sourceClient, definition, importRoot);
    Check(Path.GetFullPath(draft).StartsWith(Path.GetFullPath(importRoot) + Path.DirectorySeparatorChar), "Nedůvěryhodná ID definic neopustí pracovní adresář");
    Check(File.ReadAllText(draft).Contains("prace_1"), "Registrace se importuje z hlavní Camundy");
    Check(sourceHandler.Methods.All(m => m == HttpMethod.Get), "Import ze zdroje používá pouze požadavky GET");
    await File.WriteAllTextAsync(draft, "<definitions>edited</definitions>");
    var calls = sourceHandler.Methods.Count;
    Check(await SandboxWorkspace.ImportAsync(sourceClient, definition, importRoot) == draft && sourceHandler.Methods.Count == calls && File.ReadAllText(draft).Contains("edited"), "Opakovaný import zachovává upravený koncept bez síťových požadavků");
    handler.Response = "{\"id\":\"sandbox-deployment\",\"name\":\"sandbox\"}";
    await SandboxWorkspace.DeployAsync(api, draft, default);
    Check(handler.Body!.Contains("edited") && handler.Body.Contains("decision-data") && handler.Body.Contains("tenant-a") && handler.Body.Contains("folder/registration.bpmn"), "Testovací nasazení zachovává úpravy, závislé zdroje, tenant i názvy zdrojů");
    sourceHandler.Definitions = [definition with { Id = "old", Version = 13 }, definition,
        definition with { Id = "second-tenant", TenantId = "tenant-b" }];
    var sync = await SandboxWorkspace.SynchronizeAsync(sourceClient, importRoot);
    Check(sync.Available == 2 && sync.Imported == 2 && sync.Errors.Count == 0, "Katalog importuje nejnovější verzi pro každý proces a tenant");
    Check(File.ReadAllText(draft).Contains("edited"), "Obnovení katalogu zachovává místní úpravy");
    sourceHandler.Definitions = [definition with { Id = "new", Version = 15 }, definition,
        definition with { Id = "second-tenant", TenantId = "tenant-b" }];
    await SandboxWorkspace.SynchronizeAsync(sourceClient, importRoot);
    var catalogue = BpmnEditorHost.DiscoverModelFiles(importRoot);
    Check(catalogue.Count == 2 && !catalogue.Contains(draft) && File.Exists(draft), "Katalog zobrazuje nejnovější koncept pro tenant a ponechává starší úpravy na disku");
    Check(sourceHandler.Methods.All(m => m == HttpMethod.Get), "Synchronizace katalogu nemění zdrojovou Camundu");
    var previousRoot = Directory.GetCurrentDirectory();
    try
    {
        Directory.SetCurrentDirectory(importRoot);
        sourceHandler.Offline = true;
        var output = new StringWriter();
        var offlineTerminal = new Terminal(new StringReader("1\n1\n0\n0\n"), output);
        var sandboxCalls = handler.Calls;
        await new InteractiveConsole(api, offlineTerminal, true, sourceClient).RunAsync(CamundaConnections.SandboxAddress, default);
        Check(output.ToString().Contains("uloženými kopiemi") && output.ToString().Contains("Registrace uživatele"), "Bez připojení lze otevřít uložené kopie hlavních procesů");
        Check(handler.Calls == sandboxCalls, "Prohlížení uložených modelů nenasazuje ani nespouští procesy");
        sourceHandler.Offline = false;
    }
    finally { Directory.SetCurrentDirectory(previousRoot); }
    var completeImports = Directory.GetDirectories(Path.Combine(importRoot, ".sandbox-models", "camunda")).Length;
    sourceHandler.FailResource = true;
    await Throws<CamundaException>(() => SandboxWorkspace.ImportAsync(sourceClient, definition with { Id = "another" }, importRoot), "Neúspěšný import zdroje předává chybu");
    Check(Directory.GetDirectories(Path.Combine(importRoot, ".sandbox-models", "camunda")).Length == completeImports, "Neúspěšný import nezanechá neúplný koncept");
    await Throws<InvalidOperationException>(() => { CamundaConnections.EnsureSeparate("http://localhost:18080/engine-rest/"); return Task.CompletedTask; }, "Hlavní adresa nesmí odkazovat na místní testovací port");
    CamundaConnections.EnsureSeparate("http://localhost:8080/engine-rest/");
}
finally { if (Directory.Exists(importRoot)) Directory.Delete(importRoot, true); }
await StateTests.RunAsync(Check);
Console.WriteLine($"{count} kontrol úspěšně dokončeno.");

sealed class Stub : HttpMessageHandler
{
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    public string Response { get; set; } = "{}";
    public Dictionary<string, string> Responses { get; } = [];

    public Uri? Uri
    {
        get; private set;
    }

    public HttpMethod? Method
    {
        get; private set;
    }

    public string? Body
    {
        get; private set;
    }

    public string? ContentType
    {
        get; private set;
    }

    public int Calls
    {
        get; private set;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Calls++;
        Uri = request.RequestUri;
        Method = request.Method;
        ContentType = request.Content?.Headers.ContentType?.ToString();
        Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);

        return new HttpResponseMessage(Status) { Content = new StringContent(Responses.GetValueOrDefault(request.RequestUri!.AbsolutePath, Response), Encoding.UTF8, "application/json") };
    }
}

sealed class ImportStub : HttpMessageHandler
{
    public List<HttpMethod> Methods { get; } = [];
    public bool FailResource { get; set; }
    public bool Offline { get; set; }
    public ProcessDefinition[] Definitions { get; set; } = [];
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Methods.Add(request.Method);
        if (Offline) throw new HttpRequestException("Zdroj není dostupný");
        var path = request.RequestUri!.AbsolutePath;
        var body = path.EndsWith("/process-definition") ? JsonSerializer.Serialize(Definitions, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            : path.EndsWith("/xml") ? "{\"bpmn20Xml\":\"<definitions />\"}"
            : path.EndsWith("/resources") ? "[{\"id\":\"bpmn\",\"name\":\"folder/registration.bpmn\"},{\"id\":\"dmn\",\"name\":\"../decision.dmn\"}]"
            : path.Contains("/bpmn/") ? "<definitions id=\"prace_1\" />" : "decision-data";
        return Task.FromResult(new HttpResponseMessage(FailResource && path.EndsWith("/data") ? HttpStatusCode.InternalServerError : HttpStatusCode.OK)
        { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}
