using System.Drawing.Imaging;
using System.Text.Json;
using IronManEnv.Core;
using IronManEnv.UI;

namespace IronManEnv.Runtime;

/// <summary>
/// Developer-only rendering smoke test. Creates a real MainForm with an isolated data directory,
/// renders it to an in-process bitmap and exits. It never arms the microphone or registers the hotkey.
/// </summary>
internal static class UiSmokeTestRunner
{
    public static int Run(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var dataDir = ReadOption(args, "--data-dir") ??
                      Path.Combine(Path.GetTempPath(), "IRON-Man-Env-ui-smoke-" + Guid.NewGuid().ToString("N"));
        var screenshot = ReadOption(args, "--screenshot");
        var reportPath = ReadOption(args, "--report");
        var tabText = ReadOption(args, "--tab");
        var subTabText = ReadOption(args, "--sub-tab");
        var testClose = args.Contains("--test-close", StringComparer.OrdinalIgnoreCase);
        var ok = false;
        var error = "";
        var tabNames = new List<string>();
        var controlCount = 0;
        var closeRequested = false;
        var closeVerified = false;
        var closeHidToTray = false;
        try
        {
            using var controller = new AppController(dataDir, registerHotkey: false);
            using var form = new MainForm(controller);
            controller.AttachUi(form);
            var timer = new System.Windows.Forms.Timer { Interval = 700 };
            var ticks = 0;
            timer.Tick += (_, _) =>
            {
                ticks++;
                if (ticks == 1)
                {
                    var tabs = Descendants<TabControl>(form).FirstOrDefault();
                    if (tabs is not null && !string.IsNullOrWhiteSpace(tabText))
                    {
                        var wanted = tabText.Equals("environments", StringComparison.OrdinalIgnoreCase) ? 0
                            : tabText.Equals("quick", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
                        if (wanted < tabs.TabPages.Count) tabs.SelectedIndex = wanted;
                    }
                    if (!string.IsNullOrWhiteSpace(subTabText))
                    {
                        var inner = Descendants<TabControl>(form).Skip(1).FirstOrDefault();
                        if (inner is not null)
                        {
                            var wantedInner = subTabText.Equals("actions", StringComparison.OrdinalIgnoreCase) ? 1
                                : subTabText.Equals("layout", StringComparison.OrdinalIgnoreCase) ? 2 : 0;
                            if (wantedInner < inner.TabPages.Count) inner.SelectedIndex = wantedInner;
                        }
                    }
                    form.Refresh();
                    Application.DoEvents();
                    return;
                }

                try
                {
                    if (tabNames.Count == 0)
                    {
                        var tabs = Descendants<TabControl>(form).FirstOrDefault();
                        if (tabs is not null) tabNames.AddRange(tabs.TabPages.Cast<TabPage>().Select(p => p.Text));
                        controlCount = Descendants<Control>(form).Count();
                        if (!string.IsNullOrWhiteSpace(screenshot))
                        {
                            var full = Path.GetFullPath(screenshot);
                            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                            using var bitmap = new Bitmap(Math.Max(1, form.Width), Math.Max(1, form.Height));
                            form.DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                            bitmap.Save(full, ImageFormat.Png);
                        }
                    }

                    if (testClose && !closeRequested)
                    {
                        closeRequested = true;
                        form.Close();
                        return;
                    }

                    if (testClose)
                    {
                        closeHidToTray = !form.IsDisposed && !form.Visible;
                        closeVerified = true;
                        ok = closeHidToTray;
                    }
                    else
                    {
                        ok = true;
                    }
                    timer.Stop();
                    if (ok) form.ExitApplication();
                }
                catch (Exception ex)
                {
                    error = ex.ToString();
                }
            };
            form.Shown += (_, _) => timer.Start();
            Application.Run(form);
            if (testClose && !closeVerified && string.IsNullOrEmpty(error))
            {
                ok = false;
                error = "Closing the form ended the application instead of hiding it to the tray.";
            }
        }
        catch (Exception ex)
        {
            error = ex.ToString();
        }

        var report = new
        {
            ok,
            timestamp = DateTimeOffset.Now,
            dataDirectory = dataDir,
            tabNames,
            controlCount,
            closeRequested,
            closeHidToTray,
            screenshot,
            error
        };
        if (!string.IsNullOrWhiteSpace(reportPath))
        {
            try
            {
                var full = Path.GetFullPath(reportPath);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, JsonSerializer.Serialize(report, JsonDefaults.Options));
            }
            catch { /* exit code is authoritative */ }
        }
        return ok ? 0 : 2;
    }

    private static IEnumerable<T> Descendants<T>(Control root) where T : Control
    {
        foreach (Control child in root.Controls)
        {
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static string? ReadOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }
}
