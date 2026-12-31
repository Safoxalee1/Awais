using OtpRelay.App;
using OtpRelay.Core;

const string Group = "Awais OTP helper";
const string BotName = "Article Valley";
const int Port = 9223;
const string Variable = "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS";

// Per-monitor DPI awareness, so clicks land where they should on scaled displays.
Win32.SetProcessDpiAwarenessContext(-4);

var namesFile = Path.Combine(AppContext.BaseDirectory, "authorized.txt");
if (!File.Exists(namesFile))
{
    Console.WriteLine("Who may ask for codes? Type each name exactly as WhatsApp shows it, separated by commas.");
    var typed = (Console.ReadLine() ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    File.WriteAllLines(namesFile, typed);
}
var names = File.ReadAllLines(namesFile);
Console.WriteLine($"Authorized: {string.Join(", ", names)}   (edit {namesFile} to change)");

DevTools page;
while (true)
{
    try { page = DevTools.Connect(Port, "whatsapp"); break; }
    catch (Exception e)
    {
        if (Environment.GetEnvironmentVariable(Variable, EnvironmentVariableTarget.User) != $"--remote-debugging-port={Port}")
        {
            Console.WriteLine("\nTo read WhatsApp, its debugging port must be on. While it is on, other programs");
            Console.WriteLine("on this PC can read WhatsApp too. Turn it on? (y/n)");
            if (Console.ReadLine()?.Trim().ToLowerInvariant() != "y") return;
            Environment.SetEnvironmentVariable(Variable, $"--remote-debugging-port={Port}", EnvironmentVariableTarget.User);
        }
        Console.WriteLine($"\nNot connected: {(e is HttpRequestException or TaskCanceledException ? $"nothing is answering on port {Port}." : e.Message)}");
        WebViewSetting.Apply($"--remote-debugging-port={Port}");
        Console.WriteLine("Quit WhatsApp completely (also from the tray), open it again, then press Enter.");
        Console.WriteLine("If this message repeats, restart the PC and run this program again.");
        Console.ReadLine();
    }
}

var chat = new WhatsAppChat(page, Group);
var relay = new Relay(chat, new RequestHandler(new LoggingSource(new EnteAuthCodeSource()), BotName, names));
Console.WriteLine($"\nWatching '{Group}' every 5 seconds. Keep that chat open. Close this window to stop.");

var lastStatus = "";
while (true)
{
    string status;
    try
    {
        relay.Poll();
        status = !chat.GroupIsOpen ? $"Open the '{Group}' chat in WhatsApp."
            : $"Reading {chat.ReadMessages().Count} messages from others.";
    }
    catch (Exception e)
    {
        status = e.Message;
    }
    if (status != lastStatus) Console.WriteLine($"{DateTime.Now:T}  {status}");
    lastStatus = status;

    Thread.Sleep(5000);
    if (!page.IsOpen)
    {
        try { page = DevTools.Connect(Port, "whatsapp"); }
        catch (Exception) { continue; }
        Console.WriteLine("WhatsApp was restarted. Start this program again.");
        Console.ReadLine();
        return;
    }
}

/// <summary>Shows which account was looked up; codes are never logged.</summary>
class LoggingSource : ICodeSource
{
    private readonly ICodeSource _inner;
    public LoggingSource(ICodeSource inner) => _inner = inner;

    public OtpCode? GetCode(OtpRequest request)
    {
        Console.WriteLine($"{DateTime.Now:T}  Request for {request.Email}");
        try { return _inner.GetCode(request); }
        catch (Exception e) { Console.WriteLine(e.Message); return null; }
    }
}
