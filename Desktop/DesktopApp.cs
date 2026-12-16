using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Bakalarka.ConsoleApp;
using Camunda.Api;

namespace Bakalarka.Desktop;

internal sealed class DesktopApp : Application
{
    public static int Run() => AppBuilder.Configure<DesktopApp>().UsePlatformDetect()
        .StartWithClassicDesktopLifetime([]);
    public override void Initialize() { Styles.Add(new FluentTheme()); RequestedThemeVariant = ThemeVariant.Light; }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime) lifetime.MainWindow = new ControlWindow();
        base.OnFrameworkInitializationCompleted();
    }
}

internal sealed class ControlWindow : Window, IDesktopInteraction
{
    private readonly CancellationTokenSource shutdown = new();
    private readonly TextBlock title = new() { Text = "Vyberte prostředí", FontSize = 26, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock environment = new() { Text = "Lokální správa procesů", FontSize = 15 };
    private readonly TextBlock status = new() { Text = "Připraveno", Foreground = Brushes.SlateGray };
    private readonly TextBlock errorBanner = new() { IsVisible = false, Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, FontSize = 15 };
    private readonly StackPanel actions = new() { Spacing = 10 };
    private readonly StackPanel details = new() { Spacing = 6 };
    private readonly Queue<string> journal = new();
    private readonly TextBox log = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 160 };
    private readonly Terminal terminal;
    private TaskCompletionSource<string>? pending;

    private readonly bool launchBrowser;

    public ControlWindow(bool launchBrowser = true)
    {
        this.launchBrowser = launchBrowser;
        Title = "BPMN Studio · Camunda"; Width = 1080; Height = 780; MinWidth = 760; MinHeight = 580;
        Background = Brush.Parse("#F3F5F9");
        terminal = new Terminal(TextReader.Null, TextWriter.Null, this);
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(28) };
        var header = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 22) };
        header.Children.Add(new TextBlock { Text = "BPMN STUDIO", FontSize = 14, FontWeight = FontWeight.Bold, Foreground = Brush.Parse("#2563EB") });
        header.Children.Add(environment); header.Children.Add(title); header.Children.Add(status); header.Children.Add(errorBanner);
        root.Children.Add(header);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*") };
        var actionScroll = new ScrollViewer { Content = actions, Margin = new Thickness(0, 0, 20, 0) };
        body.Children.Add(actionScroll);
        var info = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(20), Child = new ScrollViewer { Content = details } };
        Grid.SetColumn(info, 1); body.Children.Add(info); Grid.SetRow(body, 1); root.Children.Add(body);
        var logs = new Expander { Header = "Protokol operací", Content = log, Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetRow(logs, 2); root.Children.Add(logs); Content = root;
        Opened += async (_, _) => await RunSessionAsync();
        Closed += (_, _) => { shutdown.Cancel(); pending?.TrySetCanceled(); };
    }

    private async Task RunSessionAsync()
    {
        while (!shutdown.IsCancellationRequested)
        {
            try
            {
                environment.Text = "Lokální správa procesů";
                environment.Foreground = Brushes.DarkSlateGray;
                Heading("Vyberte prostředí");
                Line("Testovací prostředí: samostatná místní Camunda na portu 18080.");
                Line("Hlavní prostředí: akce mění procesy na hlavní Camundě.");
                var selection = await terminal.Menu(["Testovací Camunda · bezpečné testování", "Hlavní Camunda · hlavní server"], shutdown.Token, "Zavřít aplikaci");
                if (selection == 0) { Close(); return; }
                var sandbox = selection == 1;
                CamundaConnections.EnsureSeparate(CamundaConnections.MainAddress);
                var address = sandbox ? CamundaConnections.SandboxAddress : CamundaConnections.MainAddress;
                environment.Text = $"{(sandbox ? "TESTOVACÍ" : "HLAVNÍ — změny na hlavním serveru")}  ·  {address}";
                environment.Foreground = sandbox ? Brush.Parse("#15803D") : Brush.Parse("#B45309");
                using var http = CamundaConnections.Create(address);
                using var source = CamundaConnections.Create(CamundaConnections.MainAddress);
                await new InteractiveConsole(new CamundaClient(http), terminal, sandbox, new CamundaClient(source))
                    .RunAsync(address, shutdown.Token, returnToEnvironmentChooser: true);
            }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                terminal.Error(ex);
                try { await terminal.Pause(shutdown.Token); }
                catch (OperationCanceledException) { return; }
                catch (BackException) { }
            }
        }
    }

    public void Line(string text)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Line(text)); return; }
        if (string.IsNullOrWhiteSpace(text)) return;
        if (text.TrimStart().StartsWith('!')) { errorBanner.Text = text.Trim(); errorBanner.IsVisible = true; }
        journal.Enqueue(text); while (journal.Count > 400) journal.Dequeue();
        log.Text = string.Join(Environment.NewLine, journal);
        details.Children.Add(new TextBlock { Text = text.Trim(), TextWrapping = TextWrapping.Wrap, FontSize = 14,
            Foreground = text.TrimStart().StartsWith('!') ? Brushes.Firebrick : Brushes.DarkSlateGray });
        while (details.Children.Count > 60) details.Children.RemoveAt(0);
    }
    public void Heading(string text)
    {
        title.Text = text; details.Children.Clear();
    }
    private Task<string> BeginPrompt(CancellationToken ct)
    {
        if (pending is not null) throw new InvalidOperationException("Nejprve dokončete předchozí zadávání.");
        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        status.Text = "Vyberte akci nebo vyplňte hodnotu";
        return AwaitInputAsync(pending, ct);
    }
    private async Task<string> AwaitInputAsync(TaskCompletionSource<string> source, CancellationToken ct)
    {
        try { return await source.Task.WaitAsync(ct); }
        finally { if (ReferenceEquals(pending, source)) pending = null; }
    }
    private void Submit(string value)
    {
        var source = pending;
        if (source is null || source.Task.IsCompleted) return;
        actions.Children.Clear(); errorBanner.IsVisible = false; status.Text = "Zpracovávám…";
        source.TrySetResult(value);
    }
    private Button Button(string label, string value)
    {
        var button = new Button { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
            HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(16, 12), MinHeight = 46 };
        button.Click += (_, _) => Submit(value);
        return button;
    }
    public async Task<int> MenuAsync(string[] choices, string back, CancellationToken ct)
    {
        actions.Children.Clear();
        var task = BeginPrompt(ct);
        for (var i = 0; i < choices.Length; i++) actions.Children.Add(Button(choices[i], (i + 1).ToString()));
        actions.Children.Add(Button(back, "0"));
        return int.Parse(await task);
    }
    public async Task<string> AskAsync(string prompt, CancellationToken ct)
    {
        actions.Children.Clear();
        var task = BeginPrompt(ct);
        actions.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, FontSize = 17 });
        var input = new TextBox { PlaceholderText = "Zadejte hodnotu", MinHeight = 44 };
        if (VariableEditor.IsSensitive(prompt)) input.PasswordChar = '●';
        actions.Children.Add(input);
        var submit = new Button { Content = "Pokračovat", Padding = new Thickness(18, 12) };
        submit.Click += (_, _) => Submit(input.Text ?? "");
        input.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { Submit(input.Text ?? ""); e.Handled = true; } };
        if (prompt.Contains("Cesta", StringComparison.OrdinalIgnoreCase) || prompt.Contains(", File]", StringComparison.OrdinalIgnoreCase))
        {
            var browse = new Button { Content = "Vybrat soubor…" };
            browse.Click += async (_, _) =>
            {
                try
                {
                    var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = "Vybrat soubor", AllowMultiple = false });
                    if (files.Count > 0 && files[0].Path.IsFile) input.Text = files[0].Path.LocalPath;
                }
                catch (Exception ex) { Line("Výběr souboru se nezdařil. " + Terminal.ErrorMessage(ex)); }
            };
            actions.Children.Add(browse);
        }
        actions.Children.Add(submit); actions.Children.Add(Button("Zrušit zadávání", ":back"));
        input.Focus();
        return await task;
    }
    public async Task<string?> EditAsync(string path, Func<string, CancellationToken, Task> save, string engine, CancellationToken ct)
    {
        var copy = BpmnEditorHost.ResolveEditableModelPath(path, Directory.GetCurrentDirectory());
        var webRoot = Path.Combine(Directory.GetCurrentDirectory(), "BpmnEditor", "dist");
        string? editorAddress = null;
        void ShowEditorActions()
        {
            actions.Children.Clear();
            status.Text = "BPMN editor je otevřen v prohlížeči";
            var link = new TextBox { Text = editorAddress, IsReadOnly = true };
            actions.Children.Add(link);
            var reopen = new Button { Content = "Otevřít editor v prohlížeči" };
            reopen.Click += (_, _) =>
            {
                try
                {
                    var start = OperatingSystem.IsLinux()
                        ? new System.Diagnostics.ProcessStartInfo("xdg-open") { ArgumentList = { editorAddress! }, UseShellExecute = false }
                        : new System.Diagnostics.ProcessStartInfo(editorAddress!) { UseShellExecute = true };
                    using var browser = System.Diagnostics.Process.Start(start);
                }
                catch (Exception ex) { Line("! Prohlížeč nelze otevřít. " + Terminal.ErrorMessage(ex)); }
            };
            actions.Children.Add(reopen);
            var back = new Button { Content = "Zavřít editor a pokračovat" };
            back.Click += (_, _) => BpmnEditorHost.TryHandleEditorCtrlC();
            actions.Children.Add(back);
        }
        Line("Upravte a uložte diagram v prohlížeči. Případné hodnoty pro migraci vyplňte v tomto okně.");
        Line("Před návratem uložte změny. Vrátit se můžete tlačítkem Zpět do aplikace v editoru.");
        return await BpmnEditorHost.RunAsync(copy, webRoot, ct, async (savedPath, token) =>
        {
            actions.Children.Clear(); status.Text = "Ukládám změny z editoru…";
            try { await save(savedPath, token); }
            finally { if (!ct.IsCancellationRequested) ShowEditorActions(); }
        }, engine, address => { editorAddress = address; ShowEditorActions(); }, desktopMode: true, launchBrowser: launchBrowser);
    }
}
