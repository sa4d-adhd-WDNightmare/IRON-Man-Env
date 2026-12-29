using IronManEnv.Core;
using IronManEnv.Runtime;
using IronManEnv.UI;

namespace IronManEnv;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\IRON-Man-Env.Desktop.SingleInstance";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--smoke-test", StringComparison.OrdinalIgnoreCase)))
            return SmokeTestRunner.Run(args);
        if (args.Any(a => string.Equals(a, "--ui-smoke-test", StringComparison.OrdinalIgnoreCase)))
            return UiSmokeTestRunner.Run(args);
        if (args.Any(a => string.Equals(a, "--model-smoke-test", StringComparison.OrdinalIgnoreCase)))
            return SpeechModelSmokeRunner.Run(args);
        if (args.Any(a => string.Equals(a, "--mic-smoke-test", StringComparison.OrdinalIgnoreCase)))
            return MicSmokeRunner.Run(args);

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ReportUnhandled(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportUnhandled(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            ReportUnhandled(e.Exception);
        };

        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            MessageBox.Show("IRON-Man-Env is already running. Open it from the notification-area tray icon.",
                "IRON-Man-Env", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        AppController? controller = null;
        MainForm? form = null;
        try
        {
            controller = new AppController();
            form = new MainForm(controller);
            controller.AttachUi(form);
            if (!string.IsNullOrWhiteSpace(controller.StartupWarning))
            {
                var warning = controller.StartupWarning!;
                form.Shown += (_, _) => MessageBox.Show(form, warning, "IRON-Man-Env — startup notice",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            Application.Run(form);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"IRON-Man-Env could not start.\r\n\r\n{ex.Message}", "IRON-Man-Env",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        finally
        {
            form?.Dispose();
            controller?.Dispose();
            mutex.ReleaseMutex();
        }
    }

    private static void ReportUnhandled(Exception? ex)
    {
        if (ex is null) return;
        try
        {
            var dir = Path.Combine(
                Environment.GetEnvironmentVariable("IRON_MAN_ENV_DATA_DIR") ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IRON-Man-Env"),
                "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "errors.log"),
                $"[{DateTimeOffset.Now:O}] {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Error reporting must never bring down the tray application.
        }
    }
}
