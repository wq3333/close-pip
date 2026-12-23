using System.Runtime.InteropServices;
using ClosePip.Core;
using ClosePip.Interop;
using ClosePip.UI;

namespace ClosePip;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        using var mutex = new Mutex(initiallyOwned: false, AppIdentity.MutexName);
        var isFirstInstance = false;
        try
        {
            isFirstInstance = mutex.WaitOne(0, exitContext: false);
        }
        catch (AbandonedMutexException)
        {
            isFirstInstance = true;
        }

        if (!isFirstInstance)
        {
            NotifyExistingInstance();
            return;
        }

        try
        {
            using var context = new TrayApplicationContext();
            Application.Run(context);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static void NotifyExistingInstance()
    {
        // The second launch usually owns foreground permission (the user just
        // started it). Lend that permission to the existing instance so its
        // settings window can come to the front.
        _ = NativeMethods.AllowSetForegroundWindow(-1);

        for (var attempt = 0; attempt < 40; attempt++)
        {
            try
            {
                using var showEvent = EventWaitHandle.OpenExisting(AppIdentity.ShowSettingsEventName);
                showEvent.Set();
                return;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(50);
            }
            catch (UnauthorizedAccessException)
            {
                break;
            }
        }

        MessageBox.Show(
            "ClosePip 已在运行，但无法唤出它的设置窗口。\n请从系统托盘打开 ClosePip。",
            "ClosePip",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }
}
