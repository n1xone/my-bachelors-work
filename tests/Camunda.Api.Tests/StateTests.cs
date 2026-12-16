using System.Net;
using System.Net.Http.Json;
using Camunda.Api;

internal static class StateTests
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        const string xml = """
        <definitions xmlns="http://www.omg.org/spec/BPMN/20100524/MODEL" xmlns:c="http://camunda.org/schema/1.0/bpmn">
          <process id="other"><userTask id="unrelated"/></process>
          <process id="arbitrary">
            <subProcess id="nested"><userTask id="input" c:formKey="someForm">
              <extensionElements><c:formData><c:formField id="grade" type="enum">
                <c:value id="A" name="Výborně"/><c:validation><c:constraint name="required" config="true"/></c:validation>
              </c:formField></c:formData></extensionElements>
            </userTask></subProcess>
            <sequenceFlow id="path" sourceRef="nested" targetRef="end"><conditionExpression>ok</conditionExpression></sequenceFlow>
            <endEvent id="end"/>
          </process>
        </definitions>
        """;
        var model = BpmnModel.Parse(xml, "arbitrary");
        check(model.Elements.All(e => e.Id != "unrelated") && model.Elements.Single(e => e.Id == "nested").Fields.Count == 0,
            "Prvky a formuláře patří konkrétnímu procesu a aktivitě");
        var input = model.Elements.Single(e => e.Id == "input");
        check(input.ParentId == "nested" && input.FormKey == "someForm" &&
            input.Fields.Single().Required && input.Fields.Single().Options.Single().Id == "A", "Povinná pole, volby a identifikátor formuláře");
        check(model.Elements.Single(e => e.Id == "path") is { SourceRef: "nested", TargetRef: "end", Condition: "ok" },
            "Zdroj, cíl a podmínka toku jsou dostupné pro analýzu");

        var handler = new StateHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://engine.test/") };
        IProcessClient api = new CamundaClient(http);
        Task<ProcessState> Read() => api.GetStateAsync("i", new ProcessActor("ours"), includeDetails: false);
        var idle = await Read();
        check(idle.Status == ProcessStatus.Active && idle.CandidateActions.Count == 0 && idle.Variables is null,
            "Bez viditelného čekání nelze odvodit dokončení nebo uváznutí");
        handler.Data["event-subscription"] = new EventSubscription[]
        {
            new("a", "message", "same", "x", "e1"), new("b", "message", "same", "y", "e2"),
            new("c", "conditional", null, "z", "e3")
        };
        var ambiguous = await Read();
        check(ambiguous.Status == ProcessStatus.Waiting && ambiguous.CandidateActions.Count == 0,
            "Nejednoznačná korelace a nepodporované události nevedou k zápisu");
        handler.Data.Remove("event-subscription");

        ActivityInstance Receive(string visit) => new(visit, "wait", null, "receiveTask", [], [], ["same-execution"]);
        handler.Data["process-instance/i/activity-instances"] = Receive("visit-1");
        var firstVisit = (await Read()).CandidateActions.Single();
        handler.Data["process-instance/i/activity-instances"] = Receive("visit-2");
        check((await api.ExecuteActionAsync(firstVisit)).Outcome == ActionOutcome.Stale && handler.Writes == 0,
            "Nový průchod stejným krokem ve stejné větvi vyžaduje novou akci");
        handler.Data["process-instance/i/activity-instances"] = new ActivityInstance("i", "def", null, "processDefinition", [], []);

        var work = new ExternalTask("free", "any", "i", "service", null, null, null, null);
        var leased = work with { Id = "own", WorkerId = "ours", LockExpirationTime = "2999-01-01T00:00:00.000+0100" };
        handler.Data["external-task"] = new[]
        {
            work, leased, leased with { Id = "foreign", WorkerId = "someone" },
            leased with { Id = "expired", LockExpirationTime = "2001-01-01T00:00:00.000+0000" },
            leased with { Id = "invalid", LockExpirationTime = "?" }, work with { Id = "failed", Retries = 0 },
            work with { Id = "paused", Suspended = true }
        };
        var owner = new ProcessActor("ours", LockedTask: leased);
        var actions = (await api.GetStateAsync("i", owner, includeDetails: false)).CandidateActions;
        check(actions.Where(a => a.Kind == ActionKind.LockExternal).Select(a => a.TargetId).SequenceEqual(["free", "expired"]),
            "Zámek lze navrhnout pouze pro volnou úlohu s dostupnými pokusy");
        check(actions.Single(a => a.Kind == ActionKind.CompleteExternal).TargetId == "own",
            "Dokončení je navrženo jen vlastníkovi platného zámku");
        handler.Data["external-task"] = new[] { leased with { ErrorMessage = "delay", Retries = 1 } };
        check((await api.GetStateAsync("i", owner, includeDetails: false)).CandidateActions.Count == 0,
            "Po chybě není prodleva před dalším pokusem považována za převzetí práce");
        handler.Data.Remove("external-task");

        var task = new UserTask("task", "anything", "input", "i", null);
        handler.Data["task"] = new[] { task, task with { Id = "delegated", DelegationState = "PENDING" },
            task with { Id = "assigned", Assignee = "other" }, task with { Id = "paused", Suspended = true } };
        var action = (await Read()).CandidateActions.Single();
        check(action.TargetId == "task", "Pozastavení, delegování a cizí přiřazení filtrují návrhy");
        var invalid = await api.ExecuteActionAsync(action with { Kind = (ActionKind)999 });
        check(invalid.Outcome == ActionOutcome.Rejected && handler.Writes == 0, "Neznámá operace neprovede zápis");
        var stale = await api.ExecuteActionAsync(action with { DefinitionId = "old" });
        check(stale.Outcome == ActionOutcome.Stale && handler.Writes == 0, "Po migraci nelze použít kandidáta předchozí verze");

        handler.WriteStatus = HttpStatusCode.Forbidden;
        var denied = await api.ExecuteActionAsync(action);
        check(denied is { Outcome: ActionOutcome.Rejected, StatusCode: HttpStatusCode.Forbidden, Error: "denied" },
            "Zamítnutí oprávnění serverem je součástí výsledku");
        handler.WriteStatus = HttpStatusCode.Conflict;
        check((await api.ExecuteActionAsync(action)).Outcome == ActionOutcome.Stale,
            "Konflikt mezi kontrolou a zápisem je rozpoznán");
        handler.WriteStatus = null;
        var before = handler.Writes;
        check((await api.ExecuteActionAsync(action)).Outcome == ActionOutcome.Unknown && handler.Writes == before + 1,
            "Po ztrátě odpovědi se zápis neopakuje");
        handler.WriteStatus = HttpStatusCode.NoContent;
        handler.Data["external-task"] = new[] { work };
        var claim = (await Read()).CandidateActions.Single(a => a.Kind == ActionKind.LockExternal);
        var unconfirmed = await api.ExecuteActionAsync(claim, actor: new ProcessActor("ours"));
        check(unconfirmed is { Outcome: ActionOutcome.Unknown, LockedTask: null } && handler.Writes == before + 2,
            "Po potvrzeném zamčení a nedostupném detailu se zápis neopakuje");
        handler.Data.Remove("external-task");
        handler.Data["task"] = Enumerable.Range(0, 101).Select(i => task with { Id = i.ToString() }).ToArray();
        check((await Read()).CandidateActions.Count == 101, "Snímek zahrnuje další stránku úloh");

        handler.FinishOnRead = true;
        handler.Data["history/process-instance/i"] = new { id = "i", state = "COMPLETED", endTime = "now" };
        var ended = await Read();
        check(ended.Status == ProcessStatus.Completed && ended.Instance is null && ended.CandidateActions.Count == 0,
            "Zánik instance během čtení přejde do historie bez zastaralých akcí");
        handler.Data["history/process-instance/i"] = new { id = "i", state = "ACTIVE" };
        check((await Read()).Status == ProcessStatus.Unknown, "Neúplná historie nepotvrzuje dokončení");
        handler.Data.Remove("history/process-instance/i");
        try { await Read(); throw new Exception("Očekávána chyba 404."); }
        catch (CamundaException ex) { check(ex.StatusCode == HttpStatusCode.NotFound, "Chybějící instance i historie vrátí 404"); }
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try { await api.GetStateAsync("i", ct: cancelled.Token); throw new Exception("Čtení nebylo zrušeno."); }
        catch (OperationCanceledException) { check(true, "Zrušení agregovaného čtení se propaguje"); }
    }

    private sealed class StateHandler : HttpMessageHandler
    {
        public Dictionary<string, object> Data { get; } = new()
        {
            ["process-instance/i"] = new ProcessInstance("i", "def", null, false, false),
            ["process-instance/i/activity-instances"] = new ActivityInstance("i", "def", null, "processDefinition", [], [])
        };
        public int Writes { get; private set; }
        public bool FinishOnRead { get; set; }
        public HttpStatusCode? WriteStatus { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath.TrimStart('/');
            if (request.Method != HttpMethod.Get)
            {
                Writes++;
                var status = WriteStatus ?? throw new HttpRequestException("Ztráta odpovědi");
                return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("denied") });
            }
            if (FinishOnRead && path.EndsWith("activity-instances")) Data.Remove("process-instance/i");
            if (path.Contains('/') && !Data.ContainsKey(path))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var body = Data.GetValueOrDefault(path, Array.Empty<object>());
            if (body is UserTask[] page)
                body = page.Skip(uri.Query.Contains("firstResult=100") ? 100 : 0).Take(100).ToArray();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });
        }
    }
}
