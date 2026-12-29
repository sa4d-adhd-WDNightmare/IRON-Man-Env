using IronManEnv.Core;
using IronManEnv.Runtime;
using Xunit;

namespace IronManEnv.Tests.Runtime;

public sealed class AppControllerTests : IDisposable
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "IRON-Man-Env-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_dataDir)) Directory.Delete(_dataDir, recursive: true); } catch { }
    }

    private AppSettings SampleSettings()
    {
        var settings = new AppSettings();
        settings.QuickTargets.Add(new QuickTarget
        {
            Id = "quick-1", Name = "Calculator", TargetPath = @"C:\Windows\System32\calc.exe",
            VoicePhrases = new() { "open calculator", "الآلة الحاسبة" }
        });
        var env = new EnvironmentProfile
        {
            Id = "env-1", Name = "My Environment", ClapCount = 2,
            VoicePhrases = new() { "start my environment" }
        };
        env.Actions.Add(new EnvironmentAction
        {
            Id = "act-1", Name = "Notepad", Kind = ActionKind.Application, Target = @"C:\Windows\System32\notepad.exe",
            Placement = new WindowPlacement { DisplayId = @"\\.\DISPLAY1", X = 0.25, Y = 0.1, Width = 0.5, Height = 0.8 }
        });
        settings.Environments.Add(env);
        return settings;
    }

    [Fact]
    public void Fresh_controller_has_empty_defaults_and_idle_microphone()
    {
        using var controller = new AppController(_dataDir, registerHotkey: false);
        Assert.Empty(controller.Settings.Environments);
        Assert.Empty(controller.Settings.QuickTargets);
        Assert.False(controller.IsListening);
        Assert.Null(controller.StartupWarning);
        Assert.True(controller.Displays.Count > 0);
    }

    [Fact]
    public async Task SaveSettings_persists_and_applies_user_created_environment()
    {
        using var controller = new AppController(_dataDir, registerHotkey: false);
        var updated = SampleSettings();

        var result = await controller.SaveSettingsAsync(updated);

        Assert.True(result.Success, string.Join("\n", result.ErrorList));
        Assert.Equal(2, controller.Settings.Environments[0].ClapCount);
        Assert.Equal("start my environment", controller.Settings.Environments[0].VoicePhrases[0]);
        Assert.False(controller.IsListening);
        Assert.True(File.Exists(controller.SettingsPath));
        var load = new IronManEnv.Persistence.SettingsStore(_dataDir).Load();
        Assert.Null(load.Warning);
        Assert.Single(load.Settings.Environments);
        Assert.Equal("My Environment", load.Settings.Environments[0].Name);
        Assert.Single(load.Settings.QuickTargets);
    }

    [Fact]
    public async Task SaveSettings_rejects_ambiguous_triggers_without_overwriting_saved_data()
    {
        using var controller = new AppController(_dataDir, registerHotkey: false);
        Assert.True((await controller.SaveSettingsAsync(SampleSettings())).Success);
        var invalid = SampleSettings();
        invalid.Environments[0].VoicePhrases.Add("open calculator");
        invalid.Environments[0].ClapCount = 3;
        invalid.Environments.Add(new EnvironmentProfile { Id = "env-2", Name = "Other", ClapCount = 3, VoicePhrases = new() { "other" } });

        var result = await controller.SaveSettingsAsync(invalid);

        Assert.False(result.Success);
        Assert.Contains(result.ErrorList, e => e.Contains("open calculator"));
        Assert.Contains(result.ErrorList, e => e.Contains("Clap count 3"));
        Assert.Equal(2, controller.Settings.Environments[0].ClapCount);
        Assert.Single(new IronManEnv.Persistence.SettingsStore(_dataDir).Load().Settings.Environments);
    }

    [Theory]
    [InlineData("NotAKey")]
    [InlineData("Space")]
    public async Task SaveSettings_rejects_unusable_shortcut(string badHotkey)
    {
        using var controller = new AppController(_dataDir, registerHotkey: false);
        var updated = SampleSettings();
        updated.Trigger.Hotkey = badHotkey;
        var result = await controller.SaveSettingsAsync(updated);
        Assert.False(result.Success);
        Assert.Contains(result.ErrorList, e => e.Contains("modifier", StringComparison.OrdinalIgnoreCase) || e.Contains("Unknown", StringComparison.OrdinalIgnoreCase));
    }
}
