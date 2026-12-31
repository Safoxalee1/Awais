using System.Runtime.InteropServices;

namespace OtpRelay.App;

internal static class Win32
{
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }

    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr window, ref Point point);

    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr memory);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);

    private const uint UnicodeText = 13;

    public static string? ReadClipboard() => WithClipboard(() =>
    {
        var data = GetClipboardData(UnicodeText);
        if (data == IntPtr.Zero) return null;
        var text = Marshal.PtrToStringUni(GlobalLock(data));
        GlobalUnlock(data);
        return text;
    });

    /// <summary>Replaces the clipboard text; null only empties it.</summary>
    public static void WriteClipboard(string? text) => WithClipboard(() =>
    {
        EmptyClipboard();
        if (text is null) return null;
        var memory = GlobalAlloc(0x0002, (UIntPtr)((text.Length + 1) * 2));
        var target = GlobalLock(memory);
        Marshal.Copy((text + "\0").ToCharArray(), 0, target, text.Length + 1);
        GlobalUnlock(memory);
        SetClipboardData(UnicodeText, memory);
        return null;
    });

    private static string? WithClipboard(Func<string?> action)
    {
        // Another program may hold the clipboard for a moment.
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (OpenClipboard(IntPtr.Zero))
            {
                try { return action(); }
                finally { CloseClipboard(); }
            }
            Thread.Sleep(50);
        }
        throw new InvalidOperationException("The clipboard is in use by another program.");
    }
}
