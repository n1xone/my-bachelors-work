using System.Text.Json;
using Camunda.Api;

internal sealed record Scenario(string Name, string Key, string File, string ExpectedEnd)
{
    private const string ExistingEmail = "existing@example.invalid";

    public async Task<int> RunAsync(IProcessClient api, ProcessInstance instance, CancellationToken ct)
    {
        var actor = new ProcessActor("demo-" + Guid.NewGuid().ToString("N"));
        var model = await api.GetModelAsync(instance.DefinitionId, ct);
        var endIds = model.Elements.Where(e => e.Type == "endEvent").Select(e => e.Id).ToHashSet();
        for (var step = 0; ; step++)
        {
            var state = await api.GetStateAsync(instance.Id, actor, includeDetails: false, ct);
            if (state.Status == ProcessStatus.Completed)
            {
                var history = await Pagination.ReadAllAsync((o, n) => api.GetActivityHistoryAsync(instance.Id, o, n, ct));
                var ends = history.Where(h => endIds.Contains(h.ActivityId) && h.EndTime != null && !h.Canceled)
                    .Select(h => h.ActivityId).ToArray();
                Console.WriteLine($"  Dokončeno | koncová událost {string.Join(", ", ends)}");
                if (!ends.Contains(ExpectedEnd)) throw new InvalidOperationException($"Očekáván konec {ExpectedEnd}.");
                return 0;
            }
            Console.WriteLine($"  {StatusText(state.Status)} | " + string.Join(", ", state.CandidateActions.Select(ActionText)));
            if (state.Incidents.Count > 0)
                throw new InvalidOperationException("Incidenty: " + string.Join(", ", state.Incidents.Select(i => i.Id)));
            if (state.Instance?.DefinitionId != instance.DefinitionId)
                throw new InvalidOperationException("Instance již neběží na spuštěné verzi.");
            if (step == 32) throw new InvalidOperationException("Dosažen limit 32 akcí.");

            var action = state.CandidateActions.FirstOrDefault(a => Supports(a) &&
                (actor.LockedTask is null || a.Kind == ActionKind.CompleteExternal));
            if (action is null)
            {
                Console.WriteLine(state.CandidateActions.Count == 0
                    ? "Čekání bez dostupné akce. Instance zůstává v enginu."
                    : "Chybí obsluha zjištěné akce. Instance zůstává v enginu.");
                return 3;
            }

            var inputs = await InputsAsync(api, action, actor, ct);
            var result = await api.ExecuteActionAsync(action, inputs, actor, ct: ct);
            var outcome = result.Outcome switch
            {
                ActionOutcome.Applied => "provedeno",
                ActionOutcome.Stale => "stav se mezitím změnil",
                ActionOutcome.Rejected => "odmítnuto",
                _ => "výsledek nelze ověřit"
            };
            Console.WriteLine($"  {ActionText(action)} ({action.TargetId}) → {outcome}");
            if (result.Outcome != ActionOutcome.Applied)
                throw new InvalidOperationException($"Akce nepotvrzena ({result.StatusCode}). Ověřte stav instance {instance.Id}.");
            actor = actor with { LockedTask = result.LockedTask };
        }
    }

    private static string StatusText(ProcessStatus status) => status switch
    {
        ProcessStatus.Active => "Probíhá",
        ProcessStatus.Waiting => "Čeká",
        ProcessStatus.Suspended => "Pozastaveno",
        ProcessStatus.Completed => "Dokončeno",
        ProcessStatus.Terminated => "Ukončeno",
        _ => "Neznámý stav"
    };

    private static string ActionText(ProcessAction action)
    {
        var label = action.Kind switch
        {
            ActionKind.SubmitForm => "Odeslat formulář",
            ActionKind.LockExternal => "Zamknout externí úlohu",
            ActionKind.CompleteExternal => "Dokončit externí úlohu",
            ActionKind.CorrelateMessage => "Doručit zprávu",
            ActionKind.SendSignal => "Odeslat signál",
            ActionKind.TriggerReceiveTask => "Aktivovat přijímací úlohu",
            _ => "Neznámá akce"
        };
        return $"{label} {action.Name ?? action.ActivityId}";
    }

    private bool Supports(ProcessAction action) => (Key, action.Kind) switch
    {
        ("prace_1", ActionKind.SubmitForm) => action.ActivityId is "reg" or "show_results",
        ("prace_1", ActionKind.LockExternal or ActionKind.CompleteExternal) =>
            action.Name is "check_user" or "create_account" or "db_save" or "send_email",
        ("prace_1", ActionKind.CorrelateMessage) => action.Name == "approve_user",
        ("order_approval", ActionKind.SubmitForm) => action.ActivityId == "review_order",
        ("order_approval", ActionKind.LockExternal or ActionKind.CompleteExternal) => action.Name == "prepare_order",
        ("order_approval", ActionKind.CorrelateMessage) => action.Name == "order_delivered",
        _ => false
    };

    private async Task<Dictionary<string, Variable>?> InputsAsync(IProcessClient api, ProcessAction action,
        ProcessActor actor, CancellationToken ct)
    {
        if (action.Kind == ActionKind.SubmitForm && action.ActivityId == "reg")
        {
            return new()
            {
                ["userFName"] = Variable.String("Jan"),
                ["userRName"] = Variable.String("Novák"),
                ["userEmail"] = Variable.String(Name == "existing" ? ExistingEmail : "new@example.invalid"),
                ["userPassword"] = Variable.String("Aa1" + Guid.NewGuid().ToString("N")),
                ["birthDate"] = new(JsonSerializer.SerializeToElement("2001-02-03T00:00:00.000+0000"), "Date")
            };
        }
        if (action.Kind == ActionKind.SubmitForm && action.ActivityId == "review_order")
            return new() { ["approved"] = Variable.Boolean(Name == "approve") };

        if (action.Kind != ActionKind.CompleteExternal) return null;
        if (action.Name == "check_user")
        {
            var inputs = await api.GetExternalTaskVariablesAsync(action.TargetId, actor.WorkerId!, ct);
            if (!inputs.TryGetValue("userEmail", out var email) || email.Value.ValueKind != JsonValueKind.String)
                throw new InvalidOperationException("Chybí e-mail pro kontrolu registrace.");
            var exists = string.Equals(email.Value.GetString()?.Trim(), ExistingEmail, StringComparison.OrdinalIgnoreCase);
            Console.WriteLine($"  Simulace kontroly uživatele → userExists={exists}");
            return new() { ["userExists"] = Variable.Boolean(exists) };
        }
        if (action.Name == "prepare_order")
            return new() { ["trackingNumber"] = Variable.String("DEMO-" + action.InstanceId) };
        return null;
    }
}
