using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Camunda.Api;
using Bakalarka.ConsoleApp;

var sourceUrl = Environment.GetEnvironmentVariable("AUDIT_SOURCE_URL") ?? throw new Exception("Nastavte AUDIT_SOURCE_URL na dočasnou testovací Camundu.");
var targetUrl = Environment.GetEnvironmentVariable("AUDIT_TARGET_URL") ?? throw new Exception("Nastavte AUDIT_TARGET_URL na druhou dočasnou testovací Camundu.");
if (new Uri(sourceUrl) == new Uri(targetUrl)) throw new Exception("Jsou vyžadovány dvě různé Camundy.");
using var http = CamundaConnections.Create(sourceUrl);
using var targetHttp = CamundaConnections.Create(targetUrl);
var api = new CamundaClient(http);
var target = new CamundaClient(targetHttp);
var key = "audit_" + Guid.NewGuid().ToString("N");
var deployments = new List<(ICamundaClient Api, string Id)>();
var instances = new List<(ICamundaClient Api, string Id)>();
var folder = Path.Combine(Path.GetTempPath(), key);
Directory.CreateDirectory(folder);
var count = 0;
void Check(bool value, string label) { if (!value) throw new Exception("CHYBA: " + label); count++; Console.WriteLine("ÚSPĚCH: " + label); }
string Model(string id, string body, string globals = "") => $$"""
<definitions xmlns="http://www.omg.org/spec/BPMN/20100524/MODEL" xmlns:c="http://camunda.org/schema/1.0/bpmn" targetNamespace="audit">{{globals}}
<process id="{{id}}" name="Original" isExecutable="true" c:historyTimeToLive="1">{{body}}</process></definitions>
""";
async Task<ProcessDefinition> Deploy(string id, string body, string globals = "")
{
    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Model(id, body, globals)));
    var deployment = await api.DeployAsync(id, stream, "audit.bpmn"); deployments.Add((api, deployment.Id));
    return (await api.GetDefinitionsAsync(0, 10000)).Where(d => d.Key == id).MaxBy(d => d.Version)!;
}
async Task<ProcessInstance> Start(ProcessDefinition definition)
{
    var instance = await api.StartByDefinitionAsync(definition.Id, businessKey: key);
    instances.Add((api, instance.Id)); return instance;
}
try
{
    var definition = await Deploy(key, """
<startEvent id="start"/><sequenceFlow id="a" sourceRef="start" targetRef="wait"/><userTask id="wait"/><sequenceFlow id="b" sourceRef="wait" targetRef="end"/><endEvent id="end"/>
""");
    var instance = await Start(definition);
    var vars = new Dictionary<string, Variable>
    {
        ["s"] = Variable.String("Příliš žluťoučký / Привет"), ["b"] = Variable.Boolean(false),
        ["i"] = Variable.Integer(-2147483648), ["l"] = Variable.Long(9007199254740993),
        ["d"] = Variable.Double(1.25), ["n"] = Variable.Null(),
        ["date"] = VariableEditor.Parse("2026-11-27T12:00:00+01:00", "Date"),
        ["json"] = VariableEditor.Parse("{\"nested\":[1,true]}", "Json"),
        ["file"] = Variable.File(Encoding.UTF8.GetBytes("file-audit"), "audit.txt", "text/plain"),
        ["obj"] = new(JsonSerializer.SerializeToElement("{\"k\":\"v\"}"), "Object", new() {
            ["serializationDataFormat"] = JsonSerializer.SerializeToElement("application/json"),
            ["objectTypeName"] = JsonSerializer.SerializeToElement("java.util.HashMap") })
    };
    await api.SetVariablesAsync(instance.Id, vars);
    var read = await api.GetVariablesAsync(instance.Id);
    foreach (var name in new[] { "s", "b", "i", "l", "d", "n", "json", "obj" })
        Check(read[name].Value.ToString() == vars[name].Value.ToString(), "Zápis a čtení typované proměnné " + name);
    Check(DateTimeOffset.Parse(read["date"].Value.GetString()!.Insert(26, ":")) == DateTimeOffset.Parse("2026-11-27T11:00:00Z"), "Časový okamžik zůstává po normalizaci časového pásma zachován");
    Check(read["file"].ValueInfo!["filename"].GetString() == "audit.txt", "Metadata souboru jsou dostupná");
    using (var bytes = await http.GetAsync("process-instance/" + instance.Id + "/variables/file/data"))
        Check(await bytes.Content.ReadAsStringAsync() == "file-audit", "Obsah nahraného souboru zůstává beze změny");
    await api.DeleteVariablesAsync(instance.Id, ["s", "n"]);
    Check(!(await api.GetVariablesAsync(instance.Id)).ContainsKey("s"), "Odstranění proměnné je uloženo");
    await api.SetSuspendedAsync(instance.Id, true);
    Check((await api.GetInstanceAsync(instance.Id)).Suspended, "Pozastavení instance je uloženo");
    await api.SetSuspendedAsync(instance.Id, false);
    Check(!(await api.GetInstanceAsync(instance.Id)).Suspended, "Instance je obnovena");
    var task = (await api.GetTasksAsync(instance.Id)).Single();
    await api.ClaimTaskAsync(task.Id, "demo"); Check((await api.GetTasksAsync(instance.Id)).Single().Assignee == "demo", "Převzetí úlohy je uloženo");
    await api.UnclaimTaskAsync(task.Id); Check((await api.GetTasksAsync(instance.Id)).Single().Assignee is null, "Uvolnění úlohy je uloženo");
    Check((await api.GetTaskFormVariablesAsync(task.Id)).ContainsKey("i"), "Proměnné formuláře úlohy jsou čitelné");
    try { await api.DeleteDeploymentAsync(definition.DeploymentId); throw new Exception("Nasazení s aktivní instancí bylo odstraněno"); }
    catch (CamundaException) { Check((await api.GetInstanceAsync(instance.Id)).Id == instance.Id, "Odstranění bez kaskády chrání běžící instanci"); }

    var draft = await SandboxWorkspace.ImportAsync(api, definition, folder);
    var edited = (await File.ReadAllTextAsync(draft)).Replace("name=\"Original\"", "name=\"Edited\"");
    await File.WriteAllTextAsync(draft, edited);
    var copiedDeployment = await SandboxWorkspace.DeployAsync(target, draft, default); deployments.Add((target, copiedDeployment.Id));
    var copied = (await target.GetDefinitionsAsync(0, 10000)).Single(d => d.Key == key);
    var testInstance = await target.StartByDefinitionAsync(copied.Id); instances.Add((target, testInstance.Id));
    Check((await target.GetBpmnAsync(copied.Id)).Bpmn20Xml.Contains("Edited"), "Upravený koncept je nasazen do oddělené Camundy");
    Check((await api.GetBpmnAsync(definition.Id)).Bpmn20Xml.Contains("Original") && (await api.GetInstanceAsync(instance.Id)).DefinitionId == definition.Id, "Testovací nasazení a spuštění nemění zdrojovou definici ani instanci");
    var publish = await SandboxWorkspace.DeployAsync(api, draft, default); deployments.Add((api, publish.Id));
    Check((await api.GetDefinitionsAsync(0, 10000)).Count(d => d.Key == key) == 2, "Publikace vytváří druhou hlavní verzi");
    Check((await api.GetInstanceAsync(instance.Id)).DefinitionId == definition.Id, "Publikace zachovává původní běžící verzi");
    await api.SubmitTaskFormAsync(task.Id, new Dictionary<string, Variable>());
    Check((await api.GetHistoryAsync(instance.Id)).State == "COMPLETED", "Odeslání formuláře dokončí proces");
    Check((await api.GetActivityHistoryAsync(instance.Id)).Any(a => a.ActivityId == "wait"), "Dokončená úloha zůstává v historii aktivit");
    Check((await api.GetProcessHistoryAsync(0, 10000)).Any(p => p.Id == instance.Id), "Dokončená instance je v přehledu historie");

    var signal = await Deploy(key + "_signal", """
<startEvent id="start"/><sequenceFlow id="a" sourceRef="start" targetRef="wait"/><intermediateCatchEvent id="wait"><signalEventDefinition signalRef="sig"/></intermediateCatchEvent><sequenceFlow id="b" sourceRef="wait" targetRef="end"/><endEvent id="end"/>
""", "<signal id=\"sig\" name=\"" + key + "_signal\"/>");
    var signal1 = await Start(signal); var signal2 = await Start(signal);
    var subscription = (await api.GetSubscriptionsAsync(signal1.Id)).Single();
    await api.SendSignalAsync(subscription.EventName!, subscription.ExecutionId, new Dictionary<string, Variable> { ["result"] = Variable.String("ok") });
    Check((await api.GetHistoryAsync(signal1.Id)).State == "COMPLETED" && (await api.GetInstanceAsync(signal2.Id)).Id == signal2.Id, "Signál míří pouze na vybranou větev procesu");

    var receive = await Deploy(key + "_receive", """
<startEvent id="start"/><sequenceFlow id="a" sourceRef="start" targetRef="wait"/><receiveTask id="wait"/><sequenceFlow id="b" sourceRef="wait" targetRef="end"/><endEvent id="end"/>
""");
    var receiver = await Start(receive);
    Check((await api.GetActivitiesAsync(receiver.Id)).ChildActivityInstances.Any(a => a.ActivityId == "wait"), "Přijímací úloha je viditelná ve stromu aktivit");
    var execution = (await api.GetExecutionsAsync(receiver.Id)).Single(e => e.ActivityId == "wait");
    await api.TriggerExecutionAsync(execution.Id);
    Check((await api.GetHistoryAsync(receiver.Id)).State == "COMPLETED", "Přijímací větev pokračuje až do dokončení");

    var parallel = await Deploy(key + "_parallel", """
<startEvent id="start"/><sequenceFlow id="a" sourceRef="start" targetRef="fork"/><parallelGateway id="fork"/>
<sequenceFlow id="b" sourceRef="fork" targetRef="left"/><sequenceFlow id="c" sourceRef="fork" targetRef="right"/>
<receiveTask id="left"/><receiveTask id="right"/><sequenceFlow id="d" sourceRef="left" targetRef="join"/>
<sequenceFlow id="e" sourceRef="right" targetRef="join"/><parallelGateway id="join"/><sequenceFlow id="f" sourceRef="join" targetRef="end"/><endEvent id="end"/>
""");
    var parallelInstance = await Start(parallel);
    var branches = await api.GetExecutionsAsync(parallelInstance.Id);
    Check(branches.Count(e => e.ActivityId is "left" or "right") == 2, "Paralelní přijímací aktivity mají různá ID větví");
    await api.TriggerExecutionAsync(branches.Single(e => e.ActivityId == "left").Id);
    Check((await api.GetExecutionsAsync(parallelInstance.Id)).Any(e => e.ActivityId == "right"), "Spuštění jedné přijímací větve zachovává druhou");
    await api.TriggerExecutionAsync(branches.Single(e => e.ActivityId == "right").Id);
    Check((await api.GetHistoryAsync(parallelInstance.Id)).State == "COMPLETED", "Paralelní přijímací větve se spojí a dokončí");

    var timer = await Deploy(key + "_timer", """
<startEvent id="start"/><sequenceFlow id="a" sourceRef="start" targetRef="wait"/><intermediateCatchEvent id="wait"><timerEventDefinition><timeDuration>P1D</timeDuration></timerEventDefinition></intermediateCatchEvent><sequenceFlow id="b" sourceRef="wait" targetRef="end"/><endEvent id="end"/>
""");
    var timed = await Start(timer);
    var job = (await api.GetJobsAsync(timed.Id)).Single();
    await api.SetJobRetriesAsync(job.Id, 5); Check((await api.GetJobsAsync(timed.Id)).Single().Retries == 5, "Počet opakování úlohy enginu je uložen");
    await api.ExecuteJobAsync(job.Id); Check((await api.GetHistoryAsync(timed.Id)).State == "COMPLETED", "Ruční spuštění časovače dokončí proces");

    var external = await Deploy(key + "_external", """
<startEvent id="start"/><sequenceFlow id="a" sourceRef="start" targetRef="work"/><serviceTask id="work" c:type="external" c:topic="audit"/><sequenceFlow id="b" sourceRef="work" targetRef="end"/><endEvent id="end"/>
""");
    var workerInstance = await Start(external);
    var work = (await api.GetExternalTasksAsync(workerInstance.Id)).Single();
    await api.LockExternalTaskAsync(work.Id, key, 60000);
    await api.FailExternalTaskAsync(work.Id, key, "Testovací chyba", 0, 0);
    Check((await api.GetIncidentsAsync(workerInstance.Id)).Any(), "Vyčerpání pokusů externí úlohy vytváří incident");
    await api.SetExternalTaskRetriesAsync(work.Id, 2);
    Check(!(await api.GetIncidentsAsync(workerInstance.Id)).Any(), "Obnovení počtu pokusů vyřeší externí incident");
    var scopedWork = (await api.GetExternalTasksAsync(workerInstance.Id)).Single();
    using (var response = await http.PostAsJsonAsync("execution/" + scopedWork.ExecutionId + "/localVariables", new
    {
        modifications = new Dictionary<string, Variable> { ["scoped"] = Variable.String("local-value") }
    })) response.EnsureSuccessStatusCode();
    var otherWorkerInstance = await Start(external);
    var locked = await api.FetchAndLockAsync(key, [new("audit", ProcessInstanceId: workerInstance.Id)]);
    Check(locked.Count == 1 && locked[0].ProcessInstanceId == workerInstance.Id && (await api.GetExternalTasksAsync(otherWorkerInstance.Id)).Single().WorkerId is null, "Načtení zamyká externí úlohu pouze vybrané instance");
    Check(locked.Single().Variables!["scoped"].Value.GetString() == "local-value", "Adresní načtení zachovává proměnné lokální větve");
    await api.CompleteExternalTaskAsync(work.Id, key);
    Check((await api.GetHistoryAsync(workerInstance.Id)).State == "COMPLETED", "Externí úloha je obnovena a dokončena");
    await api.CancelAsync(signal2.Id, "Zrušení v integračním testu");
    Check((await api.GetHistoryAsync(signal2.Id)).DeleteReason == "Zrušení v integračním testu", "Historie zachovává zadaný důvod zrušení");
    Check((await api.GetHistoryAsync(signal2.Id)).State == "EXTERNALLY_TERMINATED", "Zrušení je zaznamenáno odlišně od dokončení");
    var nested = await Deploy(key + "_nested", """
<startEvent id="start"/><sequenceFlow id="a" sourceRef="start" targetRef="scope"/>
<subProcess id="scope"><startEvent id="inner"/><sequenceFlow id="innerFlow" sourceRef="inner" targetRef="work"/>
<serviceTask id="work" c:type="external" c:topic="nested_audit"/></subProcess>
""");
    var nestedInstance = await Start(nested);
    await api.SetVariablesAsync(nestedInstance.Id, new Dictionary<string, Variable> { ["shadowed"] = Variable.String("root") });
    var nestedWork = (await api.GetExternalTasksAsync(nestedInstance.Id)).Single();
    using (var response = await http.PostAsJsonAsync("execution/" + nestedWork.ExecutionId + "/localVariables", new
    {
        modifications = new Dictionary<string, Variable> { ["shadowed"] = Variable.String("branch") }
    })) response.EnsureSuccessStatusCode();
    var nestedLocked = await api.FetchAndLockAsync(key, [new("nested_audit", ProcessInstanceId: nestedInstance.Id)]);
    Check(nestedLocked.Single().Variables!["shadowed"].Value.GetString() == "branch", "Lokální hodnota v podprocesu překrývá rodičovskou");
    Check((await api.GetVariablesAsync(nestedInstance.Id))["shadowed"].Value.GetString() == "root", "Adresní načtení nemění rodičovské hodnoty");
    var general = await api.FetchAndLockAsync(key, [new("audit")]);
    Check(general.Any(t => t.ProcessInstanceId == otherWorkerInstance.Id), "Obecný odběr bez ID instance zůstává funkční");
    var bundleKey = key + "_bundle";
    var bundle = new Dictionary<string, byte[]>
    {
        ["models/audit.bpmn"] = Encoding.UTF8.GetBytes(Model(bundleKey, "<startEvent id=\"start\"/><sequenceFlow id=\"a\" sourceRef=\"start\" targetRef=\"wait\"/><userTask id=\"wait\"/>")),
        ["forms/review.html"] = Encoding.UTF8.GetBytes("<form>audit form</form>"),
        ["decisions/audit.dmn"] = Encoding.UTF8.GetBytes($$"""
<definitions xmlns="https://www.omg.org/spec/DMN/20191111/MODEL/" xmlns:c="http://camunda.org/schema/1.0/dmn" id="Definitions" name="audit" namespace="audit">
<decision id="{{key}}_decision" name="Audit decision" c:historyTimeToLive="1"><decisionTable id="Table"><input id="Input"><inputExpression id="Expression" typeRef="string"><text>value</text></inputExpression></input><output id="Output" name="result" typeRef="string"/><rule id="Rule"><inputEntry id="When"><text>-</text></inputEntry><outputEntry id="Then"><text>"ok"</text></outputEntry></rule></decisionTable></decision></definitions>
""")
    };
    var bundleSource = await api.DeployResourcesAsync(key + " bundle", bundle, "audit-tenant"); deployments.Add((api, bundleSource.Id));
    var bundleDefinition = (await api.GetDefinitionsAsync(0, 10000)).Single(d => d.Key == bundleKey);
    var bundleDraft = await SandboxWorkspace.ImportAsync(api, bundleDefinition, folder);
    var bundleTarget = await SandboxWorkspace.DeployAsync(target, bundleDraft, default); deployments.Add((target, bundleTarget.Id));
    var resources = await target.GetDeploymentResourcesAsync(bundleTarget.Id);
    Check(resources.Select(r => r.Name).Order().SequenceEqual(bundle.Keys.Order()), "Testovací import zachovává názvy zdrojů BPMN, DMN a formulářů");
    foreach (var resource in resources)
        Check((await target.GetDeploymentResourceAsync(bundleTarget.Id, resource.Id)).SequenceEqual(bundle[resource.Name]), "Obsah zdroje balíčku je zachován: " + resource.Name);
    var targetDefinition = (await target.GetDefinitionsAsync(0, 10000)).Single(d => d.Key == bundleKey);
    Check(targetDefinition.TenantId == "audit-tenant", "Testovací balíček zachovává zdrojový tenant");
    var bundledInstance = await target.StartByDefinitionAsync(targetDefinition.Id); instances.Add((target, bundledInstance.Id));
    Check((await target.GetTasksAsync(bundledInstance.Id)).Single().TaskDefinitionKey == "wait", "Importovaný proces tenantu se provádí v oddělené Camundě");
    Console.WriteLine($"{count} kontrol skutečného enginu úspěšně dokončeno.");
}
finally
{
    foreach (var (engine, id) in instances)
        try { await engine.CancelAsync(id, "Úklid integračního testu"); } catch (CamundaException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { }
    foreach (var (engine, id) in deployments.AsEnumerable().Reverse()) await engine.DeleteDeploymentAsync(id);
    Directory.Delete(folder, true);
}
