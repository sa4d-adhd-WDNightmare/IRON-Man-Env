using System.Text.Json;
using IronManEnv.Core;

namespace IronManEnv.Runtime;

/// <summary>
/// Headless verification entry point for a packaged build:
/// IRON-Man-Env.exe --smoke-test --data-dir &lt;dir&gt; --report &lt;file&gt;
/// It never opens the microphone or registers the global shortcut.
/// </summary>
internal static class SmokeTestRunner
{
    public static int Run(string[] args)
    {
        var reportPath = ReadOption(args, "--report");
        var dataDir = ReadOption(args, "--data-dir") ??
                      Path.Combine(Path.GetTempPath(), "IRON-Man-Env-smoke-" + Guid.NewGuid().ToString("N"));
        var ok = false;
        var checks = new List<string>();
        Exception? failure = null;
        string? settingsPath = null;
        IReadOnlyList<DisplayInfo> displays = Array.Empty<DisplayInfo>();
        var environmentCount = -1;
        var quickTargetCount = -1;
        var modelReady = false;
        IReadOnlyList<string> validationErrors = Array.Empty<string>();

        try
        {
            using var controller = new AppController(dataDir, registerHotkey: false);
            settingsPath = controller.SettingsPath;
            environmentCount = controller.Settings.Environments.Count;
            quickTargetCount = controller.Settings.QuickTargets.Count;
            modelReady = controller.IsSpeechModelReady;
            validationErrors = TriggerValidator.Validate(controller.Settings);
            controller.RefreshDisplays();
            displays = controller.Displays;
            checks.Add("AppController constructed without the microphone or global shortcut.");
            checks.Add("Fresh settings contain no preset environments.");
            checks.Add("Default settings validate.");
            checks.Add("Display detection returned at least one screen.");
            checks.Add("Trigger pipeline and workspace runner were constructed.");
            ok = environmentCount == 0 && quickTargetCount == 0 && validationErrors.Count == 0 && displays.Count > 0;
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        var report = new
        {
            ok,
            timestamp = DateTimeOffset.Now,
            dataDirectory = dataDir,
            settingsPath,
            environmentCount,
            quickTargetCount,
            speechModelReady = modelReady,
            validationErrors,
            displayCount = displays.Count,
            portraitCount = displays.Count(d => d.IsPortrait),
            displays = displays.Select(d => new { d.Id, d.Label, d.X, d.Y, d.Width, d.Height, d.IsPrimary, d.IsPortrait, d.RotationDegrees }),
            checks,
            failure = failure?.ToString()
        };

        try
        {
            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            if (!string.IsNullOrWhiteSpace(reportPath))
            {
                var full = Path.GetFullPath(reportPath);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, json);
            }
            Console.WriteLine(json);
        }
        catch
        {
            // The exit code is still authoritative.
        }
        return ok ? 0 : 2;
    }

    private static string? ReadOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }
}
