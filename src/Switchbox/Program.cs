using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace CreepyVault;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var singleInstance = new Mutex(true, @"Local\Switchbox_SingleInstance_v1", out bool isNew);
        if (!isNew)
        {
            ActivateExistingInstance();
            return;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Switchbox;component/Theme.xaml", UriKind.Relative)
        });

        var window = new MainWindow();
        app.DispatcherUnhandledException += (_, e) =>
        {
            // Never surface a raw crash dialog; report inline and keep the vault responsive.
            e.Handled = true;
            window.ReportUnhandled(e.Exception);
        };
        app.Run(window);
    }

    /// <summary>Second launch: bring the running Switchbox window forward instead of showing a popup.</summary>
    private static void ActivateExistingInstance()
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            foreach (var p in Process.GetProcessesByName(current.ProcessName))
            {
                using (p)
                {
                    if (p.Id == current.Id) continue;
                    IntPtr hwnd = p.MainWindowHandle;
                    if (hwnd == IntPtr.Zero) continue;
                    if (IsIconic(hwnd)) ShowWindow(hwnd, 9); // SW_RESTORE
                    SetForegroundWindow(hwnd);
                    return;
                }
            }
        }
        catch { /* best effort */ }
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);
}
