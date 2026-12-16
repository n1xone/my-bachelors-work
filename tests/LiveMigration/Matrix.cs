using Camunda.Api;
using Bakalarka.ConsoleApp;

internal static class Matrix
{
    public static async Task Run(IProcessClient api)
    {
        var count = 0;
        void Check(bool ok, string label) { if (!ok) throw new Exception(label); Console.WriteLine("ÚSPĚCH: " + label); count++; }
        string Form(string field) => $"<extensionElements><c:formData>{field}</c:formData></extensionElements>";
        string Field(string type = "string", bool required = false) => $"<c:formField id=\"value\" type=\"{type}\">{(required ? "<c:validation><c:constraint name=\"required\" config=\"true\"/></c:validation>" : "")}</c:formField>";
        async Task Scenario(string label, string oldInput, string newInput, string oldWait, string newWait, string answers = "", bool suspended = false, bool reject = false, Action<Dictionary<string, Variable>>? verify = null, string future = "", bool advance = true, string? fault = null, bool recover = false)
        {
            var key = "migration_matrix_" + Guid.NewGuid().ToString("N");
            var folder = Path.Combine(Path.GetTempPath(), key);
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "model.bpmn");
            string Xml(string input, string wait, bool changed) => $"""
            <definitions xmlns="http://www.omg.org/spec/BPMN/20100524/MODEL" xmlns:c="http://camunda.org/schema/1.0/bpmn" targetNamespace="test">
            <message id="message" name="{key}_message"/>
            <process id="{key}" isExecutable="true" c:historyTimeToLive="1">
            <startEvent id="start"/><sequenceFlow id="a" sourceRef="start" targetRef="input"/>
            <userTask id="input">{input}</userTask><sequenceFlow id="b" sourceRef="input" targetRef="waiting"/>
            {wait}<sequenceFlow id="c" sourceRef="waiting" targetRef="future"/>
            <userTask id="future" name="{(changed ? "Nová úloha" : "Původní úloha")}">{(changed ? future : "")}</userTask>
            <sequenceFlow id="d" sourceRef="future" targetRef="end"/><endEvent id="end"/>
            </process></definitions>
            """.Replace("targetRef=\"waiting\"", wait.Contains("id=\"replacement\"") ? "targetRef=\"replacement\"" : "targetRef=\"waiting\"").Replace("sourceRef=\"waiting\"", wait.Contains("id=\"replacement\"") ? "sourceRef=\"replacement\"" : "sourceRef=\"waiting\"");
            string? id = null;
            try
            {
                await File.WriteAllTextAsync(path, Xml(oldInput, oldWait, false));
                using (var f = File.OpenRead(path)) await api.DeployAsync(key, f, "model.bpmn");
                var original = await api.StartAsync(key, new Dictionary<string, Variable> { ["value"] = Variable.String("old"), ["unrelated"] = Variable.String("keep") });
                id = original.Id;
                if (advance) await api.CompleteTaskAsync((await api.GetTasksAsync(id)).Single().Id);
                if (suspended) await api.SetSuspendedAsync(id, true);
                var taskIds = (await api.GetTasksAsync(id)).Select(t => t.Id).Order().ToArray();
                var externalIds = (await api.GetExternalTasksAsync(id)).Select(t => t.Id).Order().ToArray();
                var jobCount = (await api.GetJobsAsync(id)).Count;
                var subscriptions = (await api.GetSubscriptionsAsync(id)).Count;
                var history = (await api.GetActivityHistoryAsync(id)).Where(h => h.EndTime is not null).Select(h => h.Id).Order().ToArray();
                await File.WriteAllTextAsync(path, Xml(newInput, newWait, true));
                using var faultHttp = new HttpClient(new FaultHandler(fault)) { BaseAddress = new Uri(CamundaConnections.MainAddress) };
                var console = new InteractiveConsole(fault is null ? api : new CamundaClient(faultHttp), new Terminal(new StringReader(answers), new StringWriter()));
                Exception? failure = null;
                try { await console.ApplySavedModelAsync(path, CancellationToken.None); } catch (Exception ex) { failure = ex; }
                if (recover)
                {
                    Check(failure is not null, label + ": Částečné selhání je oznámeno");
                    Check((await api.GetInstanceAsync(id)).Suspended, label + ": Částečná aktualizace čeká na obnovu");
                    await new InteractiveConsole(api, new Terminal(new StringReader(""), new StringWriter())).ApplySavedModelAsync(path, CancellationToken.None);
                    failure = null;
                }
                if (reject) Check(failure is not null, label + ": Odmítnutí je oznámeno");
                else if (failure is not null) throw new Exception(label, failure);
                var actual = await api.GetInstanceAsync(id);
                Check(actual.Id == id && (reject ? actual.DefinitionId == original.DefinitionId : actual.DefinitionId != original.DefinitionId), label + ": Identita a verze");
                Check(actual.Suspended == suspended, label + ": Stav pozastavení je obnoven nebo zachován");
                Check(taskIds.SequenceEqual((await api.GetTasksAsync(id)).Select(t => t.Id).Order()), label + ": Aktuální úlohy jsou zachovány");
                Check(externalIds.SequenceEqual((await api.GetExternalTasksAsync(id)).Select(t => t.Id).Order()), label + ": Externí úlohy jsou zachovány");
                Check(jobCount == (await api.GetJobsAsync(id)).Count && subscriptions == (await api.GetSubscriptionsAsync(id)).Count, label + ": Časovače a odběry událostí jsou zachovány");
                Check(history.SequenceEqual((await api.GetActivityHistoryAsync(id)).Where(h => h.EndTime is not null).Select(h => h.Id).Order()), label + ": Dokončená historie je zachována");
                var values = await api.GetVariablesAsync(id);
                Check(values["unrelated"].Value.GetString() == "keep", label + ": Nesouvisející data jsou zachována");
                verify?.Invoke(values);
            }
            finally
            {
                if (id is not null) await api.CancelAsync(id, "Úklid migrační matice");
                var defs = await Pagination.ReadAllAsync((o, n) => api.GetDefinitionsAsync(o, n));
                foreach (var deployment in defs.Where(d => d.Key == key).Select(d => d.DeploymentId).Distinct()) await api.DeleteDeploymentAsync(deployment);
                Directory.Delete(folder, true);
            }
        }
        const string wait = "<userTask id=\"waiting\"/>";
        await Scenario("Pouze schéma", "", "", wait, wait);
        await Scenario("Budoucí formulář se nevyžaduje předčasně", "", "", wait, wait, future: Form(Field(required: true)));
        await Scenario("Nové nepovinné pole lze přeskočit", "", Form("<c:formField id=\"optional\" type=\"string\"/>"), wait, wait, "\n\n");
        await Scenario("Povinné pole odmítá prázdnou hodnotu a přijímá vyplněnou", "", Form("<c:formField id=\"added\" type=\"string\"><c:validation><c:constraint name=\"required\" config=\"true\"/></c:validation></c:formField>"), wait, wait, "\n\nfilled\n\n", verify: v => Check(v["added"].Value.GetString() == "filled", "Povinný vstup je uložen"));
        await Scenario("Převod String na Long odmítá neplatný vstup", Form(Field()), Form(Field("long", true)), wait, wait, "invalid\n42\n\n", verify: v => Check(v["value"].Type == "Long" && v["value"].Value.GetInt64() == 42, "Typ je převeden"));
        await Scenario("Odstranění", Form(Field()), "", wait, wait, verify: v => Check(!v.ContainsKey("value"), "Běhová proměnná je odstraněna"));
        await Scenario("Zrušení zadávání", Form(Field()), Form(Field("long", true)), wait, wait, ":back\n", reject: true, verify: v => Check(v["value"].Value.GetString() == "old", "Zrušení zachovává data"));
        await Scenario("Již pozastavená instance", Form(Field()), "", wait, wait, suspended: true);
        await Scenario("Aktuální formulář", "", Form(Field("long", true)), wait, wait, "5\n\n", advance: false);
        await Scenario("Výčet kontroluje povolené hodnoty", Form(Field()), Form("<c:formField id=\"value\" type=\"enum\"><c:value id=\"allowed\" name=\"Povoleno\"/></c:formField>"), wait, wait, "wrong\n\nallowed\n\n", verify: v => Check(v["value"].Value.GetString() == "allowed", "Výčet byl ověřen"));
        await Scenario("Chyba serveru při migraci", Form(Field()), "", wait, wait, reject: true, fault: "migration", verify: v => Check(v.ContainsKey("value"), "Neúspěšná migrace zachovává data určená k odstranění"));
        await Scenario("Chyba odstranění a opakování", Form(Field()), "", wait, wait, fault: "delete", recover: true, verify: v => Check(!v.ContainsKey("value"), "Opakování dokončí odstranění"));
        await Scenario("Ztracená odpověď migrace a opakování", Form(Field()), "", wait, wait, fault: "lost", recover: true, verify: v => Check(!v.ContainsKey("value"), "Obnova po ztracené odpovědi"));
        const string external = "<serviceTask id=\"waiting\" c:type=\"external\" c:topic=\"matrix_work\"/>";
        await Scenario("Externí úloha", "", "", external, external);
        const string timer = "<intermediateCatchEvent id=\"waiting\"><timerEventDefinition><timeDuration>P1D</timeDuration></timerEventDefinition></intermediateCatchEvent>";
        await Scenario("Časovač", "", "", timer, timer);
        const string message = "<intermediateCatchEvent id=\"waiting\"><messageEventDefinition messageRef=\"message\"/></intermediateCatchEvent>";
        await Scenario("Odběr zprávy", "", "", message, message);
        await Scenario("Výslovné mapování přejmenovaného aktuálního kroku", "", "", wait, "<userTask id=\"replacement\"/>", "2\n");
        await Scenario("Přejmenované pole", Form(Field()), Form("<c:formField id=\"renamed\" type=\"string\"/>"), wait, wait, "náhradní hodnota\n\n", verify: v => Check(!v.ContainsKey("value") && v["renamed"].Value.GetString() == "náhradní hodnota", "Hodnota přejmenovaného pole je vyžádána výslovně"));
        await Scenario("Číselné meze", Form(Field()), Form("<c:formField id=\"value\" type=\"long\"><c:validation><c:constraint name=\"min\" config=\"10\"/></c:validation></c:formField>"), wait, wait, "3\n\n12\n\n", verify: v => Check(v["value"].Value.GetInt64() == 12, "Číselné minimum je vynuceno"));
        const string parallel = "<subProcess id=\"waiting\"><startEvent id=\"s\"/><sequenceFlow id=\"p1\" sourceRef=\"s\" targetRef=\"fork\"/><parallelGateway id=\"fork\"/><sequenceFlow id=\"p2\" sourceRef=\"fork\" targetRef=\"left\"/><sequenceFlow id=\"p3\" sourceRef=\"fork\" targetRef=\"right\"/><userTask id=\"left\"/><userTask id=\"right\"/></subProcess>";
        await Scenario("Paralelní podproces", "", "", parallel, parallel);
        await Scenario("Nekompatibilní aktuální aktivita", "", "", wait, external, "0\n", reject: true);
        Console.WriteLine($"MATICE: {count} kontrol úspěšně dokončeno.");
    }
}

internal sealed class FaultHandler(string? mode) : DelegatingHandler(new HttpClientHandler())
{
    private bool fired;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        var match = mode == "delete" ? path.EndsWith("/variables") && request.Method == HttpMethod.Post : path.EndsWith("/migration/execute");
        if (mode is not null && match && !fired)
        {
            fired = true;
            if (mode == "lost") { using var response = await base.SendAsync(request, ct); response.EnsureSuccessStatusCode(); throw new HttpRequestException("Simulovaná ztráta odpovědi"); }
            return new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError) { Content = new StringContent("Vložená testovací chyba") };
        }
        return await base.SendAsync(request, ct);
    }
}
