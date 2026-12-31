using System.Diagnostics;
using Microsoft.Win32;

namespace OtpRelay.App;

/// <summary>
/// The environment variable does not reach every packaged app, so the same argument is also
/// set through WebView2's registry override, for WhatsApp only.
/// </summary>
internal static class WebViewSetting
{
    public static void Apply(string argument)
    {
        var running = Process.GetProcesses()
            .Where(p => p.ProcessName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.ProcessName + ".exe")
            .Distinct()
            .ToList();
        Console.WriteLine(running.Count == 0
            ? "WhatsApp is not running."
            : $"WhatsApp processes running: {string.Join(", ", running)}");

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(
                @"Software\Policies\Microsoft\Edge\WebView2\AdditionalBrowserArguments");
            foreach (var name in running.Append("WhatsApp.exe").Append("WhatsApp.Root.exe").Distinct())
                key.SetValue(name, argument);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
        {
            Console.WriteLine("Could not write the registry setting. Run this program once as administrator.");
        }
    }
}
