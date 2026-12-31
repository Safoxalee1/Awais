using OtpRelay.App;
using OtpRelay.Core;

// Per-monitor DPI awareness, so clicks land where they should on scaled displays.
Win32.SetProcessDpiAwarenessContext(-4);

Console.WriteLine("OTP helper - type an email and press Enter. Empty line quits.");
var source = new EnteAuthCodeSource();

while (true)
{
    Console.Write("\nEmail: ");
    var email = Console.ReadLine()?.Trim().ToLowerInvariant();
    if (string.IsNullOrEmpty(email)) break;

    var request = RequestParser.Parse($"@bot Zoho {email}", "bot");
    if (request is null) { Console.WriteLine("That is not a full email address."); continue; }

    try
    {
        var code = source.GetCode(request);
        if (code is null) { Console.WriteLine("Could not get the code from Ente Auth."); continue; }

        var reply = RequestHandler.Format(code);
        Win32.WriteClipboard(reply);
        Console.WriteLine(reply);
        Console.WriteLine("Copied. In WhatsApp, choose Reply on the request, then Ctrl+V.");
    }
    catch (Exception e)
    {
        Console.WriteLine(e.Message);
    }
}
