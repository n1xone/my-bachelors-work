using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bakalarka.Desktop;
using Bakalarka.ConsoleApp;

AppBuilder.Configure<DesktopApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
var count = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("CHYBA: " + name);
    Console.WriteLine("ÚSPĚCH: " + name); count++;
}
void PumpUntil(Func<bool> done)
{
    var deadline = DateTime.UtcNow.AddSeconds(10);
    while (!done() && DateTime.UtcNow < deadline) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
    Check(done(), "Operace rozhraní byla dokončena");
}
string Label(Button b) => b.Content is TextBlock t ? t.Text ?? "" : b.Content?.ToString() ?? "";
Button Find(Window w, string label) => w.GetVisualDescendants().OfType<Button>().First(b => Label(b) == label);
void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

// Ověřit skutečné ovládací prvky bez grafické relace a požadavků na Camundu.
var window = new ControlWindow();
var menu = window.MenuAsync(["První akce", "Druhá akce"], "Zpět", default);
window.ApplyTemplate(); window.Measure(new Size(1080, 780)); window.Arrange(new Rect(0, 0, 1080, 780));
Click(Find(window, "Druhá akce"));
PumpUntil(() => menu.IsCompleted);
Check(menu.Result == 2, "Tlačítko desktopové nabídky vrací vybranou operaci");
var ask = window.AskAsync("Testovací hodnota", default);
window.Measure(new Size(1080, 780)); window.Arrange(new Rect(0, 0, 1080, 780));
var input = window.GetVisualDescendants().OfType<TextBox>().First(t => !t.IsReadOnly);
input.Text = "42";
Click(Find(window, "Pokračovat"));
PumpUntil(() => ask.IsCompleted);
Check(ask.Result == "42", "Zadaná hodnota je předána existujícímu postupu");
var secretInput = window.AskAsync("Přístupový token [accessToken, String]", default);
window.Measure(new Size(1080, 780)); window.Arrange(new Rect(0, 0, 1080, 780));
Check(window.GetVisualDescendants().OfType<TextBox>().First(t => !t.IsReadOnly).PasswordChar != '\0', "Citlivý token je maskován stejně jako heslo");
Click(Find(window, "Pokračovat")); PumpUntil(() => secretInput.IsCompleted);
var terminal = new Terminal(TextReader.Null, TextWriter.Null, window);
var cancelled = terminal.Ask("Zrušit zadávání", default);
window.Measure(new Size(1080, 780)); window.Arrange(new Rect(0, 0, 1080, 780));
Click(Find(window, "Zrušit zadávání"));
PumpUntil(() => cancelled.IsCompleted);
Check(cancelled.Exception?.InnerException is BackException, "Zrušení vstupu zachovává význam návratu v postupu");
using (var cancellation = new CancellationTokenSource())
{
    var waiting = window.MenuAsync(["Čekat"], "Zpět", cancellation.Token);
    cancellation.Cancel(); PumpUntil(() => waiting.IsCompleted);
    Check(waiting.IsCanceled, "Čekající desktopový vstup se při ukončení zruší");
}
Console.WriteLine($"{count} desktopových kontrol úspěšně dokončeno.");

if (Environment.GetEnvironmentVariable("AUDIT_DESKTOP_URL") is { } auditUrl)
{
    var live = Live.RunAsync(auditUrl);
    var deadline = DateTime.UtcNow.AddMinutes(3);
    while (!live.IsCompleted && DateTime.UtcNow < deadline) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
    if (!live.IsCompleted) throw new Exception("Vypršel časový limit živých desktopových testů.");
    live.GetAwaiter().GetResult();
}
