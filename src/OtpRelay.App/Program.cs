using System.Windows.Forms;
using OtpRelay.App;

// Per-monitor DPI awareness, so clicks land where they should on scaled displays.
Win32.SetProcessDpiAwarenessContext(-4);
Application.EnableVisualStyles();
Application.SetCompatibleTextRenderingDefault(false);
SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
Application.Run(new MainForm());
