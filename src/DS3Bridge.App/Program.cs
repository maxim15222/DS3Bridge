using System.Threading;

namespace DS3Bridge.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        bool showOnStart = args.Any(a => a.Equals("--show", StringComparison.OrdinalIgnoreCase));
        using var mutex = new Mutex(true, @"Local\DS3Bridge_Tray", out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var showEvent = EventWaitHandle.OpenExisting(@"Local\DS3Bridge_Show");
                showEvent.Set();
            }
            catch
            {
                MessageBox.Show(
                    "DS3Bridge уже запущен. Иконка программы находится в области уведомлений (трей).",
                    "DS3Bridge",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var log = new AppLog();
        using var context = new TrayContext(log, showOnStart);
        Application.Run(context);
    }
}
