using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace OtpRelay.App;

/// <summary>
/// Turns on the debugging port for WhatsApp only, through WebView2's per-program registry override.
/// Writing it needs administrator approval once.
/// </summary>
internal static class WebViewSetting
{
    private const string Key = @"SOFTWARE\Policies\Microsoft\Edge\WebView2\AdditionalBrowserArguments";
    private const string Program = "WhatsApp.Root.exe";
    // Earlier builds set this for every WebView2 program, so other apps could take the port.
    private const string OldVariable = "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS";

    public static bool IsOn
    {
        get
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = root.OpenSubKey(Key);
            return key?.GetValue(Program) as string == Worker.Argument && !HasOldVariable;
        }
    }

    private static bool HasOldVariable =>
        Environment.GetEnvironmentVariable(OldVariable, EnvironmentVariableTarget.User) == Worker.Argument;

    public static bool TurnOn(Action<string> log)
    {
        if (HasOldVariable)
            Environment.SetEnvironmentVariable(OldVariable, null, EnvironmentVariableTarget.User);

        try
        {
            using var reg = Process.Start(new ProcessStartInfo("reg.exe",
                $"add \"HKLM\\{Key}\" /v {Program} /t REG_SZ /d \"{Worker.Argument}\" /f /reg:64")
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })!;
            reg.WaitForExit();
            if (reg.ExitCode == 0) return true;
            log("Windows could not save the setting.");
        }
        catch (Win32Exception)
        {
            log("Administrator approval was not given.");
        }
        return false;
    }
}
