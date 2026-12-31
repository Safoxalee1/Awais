using System.Diagnostics;
using System.Drawing;
using System.Text.RegularExpressions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using OtpRelay.Core;

namespace OtpRelay.App;

/// <summary>
/// Drives the Ente Auth window: search the email, click the card, take the copied code.
/// Ente Auth must be unlocked and not already searching.
/// </summary>
public class EnteAuthCodeSource : ICodeSource
{
    // Positions inside the window at 100% display scaling, measured from screenshots.
    private const int SearchFromRight = 24, SearchY = 28;
    private const int CardX = 195, CardY = 100;

    // Kept alive so that Ente Auth keeps its accessibility text switched on.
    private static readonly UIA3Automation Automation = new();

    public OtpCode? GetCode(OtpRequest request)
    {
        var window = Process.GetProcesses()
            .FirstOrDefault(p => p.MainWindowTitle == "Ente Auth")?.MainWindowHandle
            ?? throw new InvalidOperationException("Ente Auth is not open.");

        if (Win32.IsIconic(window)) Win32.ShowWindow(window, 9);
        // Windows only lets a background program switch windows right after a key press.
        Keyboard.Press(VirtualKeyShort.ALT);
        Win32.SetForegroundWindow(window);
        Keyboard.Release(VirtualKeyShort.ALT);
        Thread.Sleep(400);
        // Never type or click into another program.
        if (Win32.GetForegroundWindow() != window)
            throw new InvalidOperationException("Could not bring Ente Auth to the front.");

        Win32.GetClientRect(window, out var area);
        var origin = new Win32.Point();
        Win32.ClientToScreen(window, ref origin);
        var scale = Win32.GetDpiForWindow(window) / 96.0;

        Point At(double x, double y) => new(origin.X + (int)x, origin.Y + (int)y);
        var search = At(area.Right - SearchFromRight * scale, SearchY * scale);

        Mouse.LeftClick(search);
        Thread.Sleep(500);
        try
        {
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
            Keyboard.Type(request.Email);
            Thread.Sleep(900);

            // Do not hand out a code that is about to expire.
            if (SecondsLeft() < 8) Thread.Sleep((SecondsLeft() + 1) * 1000);

            Win32.WriteClipboard(null);
            Mouse.LeftClick(At(CardX * scale, CardY * scale));
            Thread.Sleep(600);
            var code = Win32.ReadClipboard()?.Replace(" ", "");
            Win32.WriteClipboard(null);
            var secondsLeft = SecondsLeft();

            if (code is null || !Regex.IsMatch(code, @"^\d{6}$")) return null;
            return Check(window, request, code, secondsLeft);
        }
        finally
        {
            // The same button closes the search.
            if (Win32.GetForegroundWindow() == window) Mouse.LeftClick(search);
        }
    }

    /// <summary>
    /// If Windows can read the card text, make sure it is the right account and take the next code.
    /// </summary>
    private static OtpCode? Check(IntPtr window, OtpRequest request, string code, int secondsLeft)
    {
        // Ente Auth builds its accessibility text only after being asked, so ask again.
        var text = "";
        for (var attempt = 0; attempt < 4 && !text.Contains('@'); attempt++)
        {
            if (attempt > 0) Thread.Sleep(500);
            text = string.Join("\n", Automation.FromHandle(window)
                .FindAllDescendants()
                .Select(e => e.Properties.Name.ValueOrDefault ?? ""));
        }

        var emails = Regex.Matches(text, @"[\w.+-]+@[\w-]+(\.[\w-]+)+")
            .Select(m => m.Value.ToLowerInvariant()).Distinct().ToList();
        if (emails.Count == 0) return new OtpCode(code, secondsLeft, null);
        if (emails.Count != 1 || emails[0] != request.Email) return null;

        var codes = Regex.Matches(text, @"(?<!\d)\d{3} ?\d{3}(?!\d)")
            .Select(m => m.Value.Replace(" ", "")).ToList();
        var next = codes.Contains(code) ? codes.FirstOrDefault(c => c != code) : null;
        return new OtpCode(code, secondsLeft, next);
    }

    private static int SecondsLeft() => 30 - (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 30);
}
