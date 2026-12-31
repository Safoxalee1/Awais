using OtpRelay.Core;

namespace OtpRelay.App;

/// <summary>Connects to WhatsApp and checks the group until stopped.</summary>
internal static class Worker
{
    public const int Port = 9223;
    public const string Variable = "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS";
    public static readonly string Argument = $"--remote-debugging-port={Port}";

    public static void Run(Settings settings, Action<string> log, CancellationToken stop)
    {
        var codes = new LoggingSource(new EnteAuthCodeSource(), log);
        var handler = new RequestHandler(codes, settings.BotName, settings.Authorized, settings.Replies);
        var wait = TimeSpan.FromSeconds(settings.Seconds);

        DevTools? page = null;
        WhatsAppChat? chat = null;
        Relay? relay = null;
        var last = "";
        do
        {
            string status;
            try
            {
                if (page is null || !page.IsOpen)
                {
                    page?.Dispose();
                    page = DevTools.Connect(Port, "whatsapp");
                    // A new relay ignores everything already in the chat.
                    chat = new WhatsAppChat(page, settings.Group);
                    relay = new Relay(chat, handler);
                }
                relay!.Poll();
                status = chat!.GroupIsOpen
                    ? $"Watching '{settings.Group}'."
                    : $"Open the '{settings.Group}' chat in WhatsApp.";
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                status = $"WhatsApp is not answering on port {Port}. Quit it completely (also from the tray) " +
                         "and open it again. If this stays, restart the PC.";
            }
            catch (Exception e)
            {
                status = e.Message;
            }
            if (status != last) log(status);
            last = status;
        }
        while (!stop.WaitHandle.WaitOne(wait));
        page?.Dispose();
    }

    /// <summary>Shows which account was looked up; codes are never logged.</summary>
    private sealed class LoggingSource : ICodeSource
    {
        private readonly ICodeSource _inner;
        private readonly Action<string> _log;

        public LoggingSource(ICodeSource inner, Action<string> log) => (_inner, _log) = (inner, log);

        public OtpCode? GetCode(OtpRequest request)
        {
            _log($"Request for {request.Email}");
            try
            {
                var code = _inner.GetCode(request);
                _log(code is null ? "Could not get the code." : "Code found.");
                return code;
            }
            catch (Exception e) { _log(e.Message); return null; }
        }
    }
}
