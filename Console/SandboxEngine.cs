using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace Bakalarka.ConsoleApp;

internal static class SandboxEngine
{
    public static async Task EnsureRunningAsync(Terminal ui, CancellationToken ct)
    {
        CamundaConnections.EnsureSeparate(CamundaConnections.MainAddress);
        using var http = CamundaConnections.Create(CamundaConnections.SandboxAddress);
        http.Timeout = TimeSpan.FromSeconds(3);
        await EnsureReadyAsync(() => IsReadyAsync(http, ct), async () =>
        {
            var compose = Path.GetFullPath("docker-compose.sandbox.yml");
            if (!File.Exists(compose)) throw new FileNotFoundException("Chybí konfigurace lokální Camundy.", compose);
            ui.Line("  Spouštím lokální Camundu na portu 18080… První spuštění může stahovat Docker image.");
            var start = new ProcessStartInfo("docker")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "compose", "-f", compose, "up", "-d", "camunda-sandbox" }
            };
            Process process;
            try { process = Process.Start(start) ?? throw new InvalidOperationException("Docker se nepodařilo spustit."); }
            catch (System.ComponentModel.Win32Exception ex)
            { throw new InvalidOperationException("Pro automatické spuštění nainstalujte a spusťte Docker s Compose.", ex); }
            using (process)
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                async Task ForwardAsync(StreamReader reader)
                {
                    while (await reader.ReadLineAsync(ct) is { } line) ui.Line(line);
                }
                var output = ForwardAsync(process.StandardOutput);
                var errors = ForwardAsync(process.StandardError);
                timeout.CancelAfter(TimeSpan.FromMinutes(10));
                try { await process.WaitForExitAsync(timeout.Token); }
                catch (OperationCanceledException)
                {
                    if (!process.HasExited) process.Kill(entireProcessTree: true);
                    ct.ThrowIfCancellationRequested();
                    throw new InvalidOperationException("Vypršel čas pro spuštění Dockeru. Zkuste akci znovu.");
                }
                await Task.WhenAll(output, errors);
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("Docker nespustil testovací Camundu. Zkontrolujte výpis výše a běh Dockeru; potom akci opakujte.");
            }
        }, ui, ct);
    }

    internal static async Task EnsureReadyAsync(Func<Task<bool>> probe, Func<Task> start, Terminal ui,
        CancellationToken ct, int attempts = 90, TimeSpan? interval = null)
    {
        ct.ThrowIfCancellationRequested();
        if (await probe()) return;
        await start();
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            if (await probe())
            {
                ui.Success("Lokální Camunda je připravena na portu 18080.");
                return;
            }
            if (attempt % 5 == 0) ui.Line("  Čekám na připravenost lokální Camundy (18080)…");
            await Task.Delay(interval ?? TimeSpan.FromSeconds(2), ct);
        }
        throw new InvalidOperationException("Lokální Camunda na portu 18080 není připravena. Zkontrolujte výpis Dockeru a zkuste akci znovu.");
    }

    private static async Task<bool> IsReadyAsync(HttpClient http, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync("engine", ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new InvalidOperationException("Testovací Camunda vyžaduje přihlášení. Nastavte CAMUNDA_SANDBOX_USERNAME a CAMUNDA_SANDBOX_PASSWORD.");
            if (!response.IsSuccessStatusCode) return false;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return json.RootElement.ValueKind == JsonValueKind.Array
                && json.RootElement.EnumerateArray().Any(e => e.TryGetProperty("name", out var name) && name.GetString() == "default");
        }
        catch (HttpRequestException) { return false; }
        catch (JsonException) { return false; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
    }
}
