using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bakalarka.ConsoleApp;
using Bakalarka.Desktop;
using Camunda.Api;

internal static class Live
{
    public static async Task RunAsync(string address)
    {
        using var http = CamundaConnections.Create(address);
        var api = new CamundaClient(http);
        var key = "aaa_desktop_" + Guid.NewGuid().ToString("N");
        var oldUrl = Environment.GetEnvironmentVariable("CAMUNDA_URL");
        var oldRoot = Directory.GetCurrentDirectory();
        var folder = Path.Combine(Path.GetTempPath(), key); Directory.CreateDirectory(folder);
        var deployments = new List<string>();
        ControlWindow? window = null;
        string? instanceId = null;
        string Model(bool updated) => $$"""
<definitions xmlns="http://www.omg.org/spec/BPMN/20100524/MODEL" xmlns:c="http://camunda.org/schema/1.0/bpmn" targetNamespace="audit">
<process id="{{key}}" name="Test desktopu" isExecutable="true" c:historyTimeToLive="1"><startEvent id="start"/><sequenceFlow id="a" sourceRef="start" targetRef="task"/>
<userTask id="task" name="Kontrola"><extensionElements><c:formData><c:formField id="name" label="Jméno" type="string"/>{{(updated ? "<c:formField id=\"added\" label=\"Doplněná hodnota\" type=\"string\"><c:validation><c:constraint name=\"required\" config=\"true\"/></c:validation></c:formField>" : "")}}</c:formData></extensionElements></userTask>
<sequenceFlow id="b" sourceRef="task" targetRef="end"/><endEvent id="end"/></process></definitions>
""";
        string Label(Button b) => b.Content is TextBlock text ? text.Text ?? "" : b.Content?.ToString() ?? "";
        async Task Wait(Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (!ready()) { if (DateTime.UtcNow > deadline) throw new Exception("Vypršel časový limit desktopového rozhraní"); await Task.Delay(10); }
        }
        async Task Click(Window owner, string label, bool contains = false)
        {
            Button? button = null;
            await Wait(() => (button = owner.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled && (contains ? Label(b).Contains(label) : Label(b) == label))) is not null);
            button!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(20);
        }
        async Task Reply(Window owner, string text)
        {
            TextBox? input = null;
            await Wait(() => (input = owner.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.IsEffectivelyVisible && !t.IsReadOnly && !t.AcceptsReturn)) is not null);
            input!.Text = text;
            await Click(owner, "Pokračovat");
        }
        void Check(bool value, string message) { if (!value) throw new Exception(message); Console.WriteLine("ÚSPĚCH ŽIVÉHO DESKTOPU: " + message); }
        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Model(false)));
            deployments.Add((await api.DeployAsync(key, stream, "model.bpmn")).Id);
            var builtEditor = Path.Combine(oldRoot, "BpmnEditor", "dist");
            foreach (var file in Directory.EnumerateFiles(builtEditor, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(folder, "BpmnEditor", "dist", Path.GetRelativePath(builtEditor, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(file, destination);
            }
            Directory.SetCurrentDirectory(folder);
            Environment.SetEnvironmentVariable("CAMUNDA_URL", address);
            window = new ControlWindow(launchBrowser: false); window.Show();
            await Click(window, "Hlavní Camunda · hlavní server");
            await Click(window, "Modely procesů — výběr a spuštění");
            await Click(window, key, true);
            await Click(window, "Spustit tuto verzi");
            await Reply(window, key);
            await Reply(window, ""); // další proměnné
            await Click(window, "Pozastavit / obnovit");
            instanceId = (await api.GetInstancesAsync(key)).Single().Id;
            Check((await api.GetInstanceAsync(instanceId)).Suspended, "Spuštění a pozastavení tlačítky aplikace");
            await Click(window, "Pozastavit / obnovit");
            await Wait(() => window.GetVisualDescendants().OfType<Button>().Any(b => Label(b) == "Úlohy"));
            Check(!(await api.GetInstanceAsync(instanceId)).Suspended, "Obnovení tlačítkem aplikace");
            await Click(window, "Zpět");
            await Click(window, "Modely procesů — výběr a spuštění");
            await Click(window, key, true);
            await Click(window, "Upravit živý proces ve vizualizátoru");
            TextBox? editorLink = null;
            await Wait(() => (editorLink = window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.IsReadOnly && t.Text?.StartsWith("http://127.0.0.1:") == true)) is not null);
            using var editorHttp = new HttpClient { BaseAddress = new Uri(editorLink!.Text!) };
            var editorModel = System.Text.Json.JsonDocument.Parse(await editorHttp.GetStringAsync("api/model"));
            Check(editorModel.RootElement.GetProperty("desktopMode").GetBoolean(), "Desktop otevírá webový editor se zadáváním v aplikaci");
            var saving = editorHttp.PutAsync("api/model", new StringContent(Model(true), Encoding.UTF8, "application/xml"));
            await Reply(window, "Alice"); await Reply(window, "");
            await Reply(window, "Doplněno v aplikaci"); await Reply(window, "");
            using var savedResponse = await saving;
            Check(savedResponse.IsSuccessStatusCode, "Uložení v prohlížeči se dokončí po zadání desktopového formuláře");
            var vars = await api.GetVariablesAsync(instanceId);
            Check(vars["added"].Value.GetString() == "Doplněno v aplikaci" && !(await api.GetInstanceAsync(instanceId)).Suspended,
                "Webový editor uloží a migruje živou instanci s údaji z hlavního okna");
            Check((await api.GetTasksAsync(instanceId)).Single().TaskDefinitionKey == "task", "Migrace z aplikace zachovává aktuální úlohu");
            using var closedResponse = await editorHttp.DeleteAsync("api/editor");
            Check(closedResponse.IsSuccessStatusCode, "Návrat z prohlížeče ukončí relaci editoru");
            await Click(window, "Aktivní procesy — úlohy a ovládání");
            await Click(window, key, true);
            await Click(window, "Úlohy"); await Click(window, "Kontrola", true);
            await Click(window, "Vyplnit údaje a dokončit");
            await Reply(window, "Upravená Alice"); await Reply(window, ""); await Reply(window, "");
            await Reply(window, ""); // potvrzení přehledu dokončené historie
            Check((await api.GetHistoryAsync(instanceId)).State == "COMPLETED", "Odeslání desktopového formuláře dokončí skutečný proces");
            await Click(window, "Zpět k výběru Camundy");
            Check(window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Lokální správa procesů"), "Výběr prostředí obnoví neutrální označení serveru");
            await Click(window, "Zavřít aplikaci");
            Check(!window.IsVisible, "Přepínání prostředí a zavření aplikace");
            using var unavailable = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            unavailable.Start();
            var unusedPort = ((System.Net.IPEndPoint)unavailable.LocalEndpoint).Port;
            unavailable.Stop();
            Environment.SetEnvironmentVariable("CAMUNDA_URL", $"http://127.0.0.1:{unusedPort}/engine-rest/");
            window = new ControlWindow(launchBrowser: false); window.Show();
            await Click(window, "Hlavní Camunda · hlavní server");
            await Click(window, "Modely procesů — výběr a spuštění");
            await Wait(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.TrimStart().StartsWith('!') == true));
            await Click(window, "Zpět k výběru Camundy");
            Check(window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Lokální správa procesů"), "Výběr prostředí obnoví neutrální označení serveru");
            await Click(window, "Zavřít aplikaci");
            Check(!window.IsVisible, "Po chybě nedostupné Camundy lze pokračovat v ovládání aplikace");
        }
        finally
        {
            window?.Close();
            Environment.SetEnvironmentVariable("CAMUNDA_URL", oldUrl); Directory.SetCurrentDirectory(oldRoot);
            foreach (var process in await api.GetInstancesAsync(key)) await api.CancelAsync(process.Id, "Úklid desktopového testu");
            foreach (var definition in await api.GetDefinitionsAsync(0, 10000))
                if (definition.Key == key && !deployments.Contains(definition.DeploymentId)) deployments.Add(definition.DeploymentId);
            foreach (var id in deployments) await api.DeleteDeploymentAsync(id);
            Directory.Delete(folder, true);
        }
    }
}
