using System.Text.Json;
using IronManEnv.Core;
using Xunit;

namespace IronManEnv.Tests.Core;

public class ModelContractTests
{
    // ---------------------------------------------------------------- Defaults

    [Fact]
    public void AppSettings_Defaults_HaveNoPresetEnvironmentsOrQuickTargets()
    {
        var settings = new AppSettings();

        Assert.Equal(1, settings.SchemaVersion);
        Assert.Empty(settings.Environments);
        Assert.Empty(settings.QuickTargets);
        Assert.Empty(settings.DisplayLabels);
        Assert.NotNull(settings.Trigger);
        Assert.Equal("Ctrl+Alt+Space", settings.Trigger.Hotkey);
    }

    [Fact]
    public void EnvironmentProfile_Defaults_AreOptInForClapsAndActions()
    {
        var env = new EnvironmentProfile();

        Assert.Null(env.ClapCount);
        Assert.Empty(env.VoicePhrases);
        Assert.Empty(env.Actions);
        Assert.False(string.IsNullOrWhiteSpace(env.Id));
        Assert.Equal(MissingDisplayBehavior.CancelIfMissing, env.MissingDisplayBehavior);
    }

    [Fact]
    public void EnvironmentAction_Defaults_LaunchNewEnabledNoPlacement()
    {
        var action = new EnvironmentAction();

        Assert.True(action.Enabled);
        Assert.Equal(ExistingWindowBehavior.LaunchNew, action.IfRunning);
        Assert.Null(action.Placement);
        Assert.False(action.RunHidden);
        Assert.False(action.ConfirmBeforeRun);
        Assert.Equal(ActionKind.Application, action.Kind);
    }

    [Fact]
    public void WindowPlacement_Defaults_AreNormalStateOnTheRightHalf()
    {
        var placement = new WindowPlacement();

        Assert.Equal(0.0, placement.X);
        Assert.Equal(0.0, placement.Y);
        Assert.Equal(0.5, placement.Width);
        Assert.Equal(1.0, placement.Height);
        Assert.Equal(PlacementState.Normal, placement.State);
        Assert.Equal("", placement.DisplayId);
    }

    [Fact]
    public void FreshEntities_GetUniqueIds()
    {
        var a = new EnvironmentProfile();
        var b = new EnvironmentProfile();

        Assert.NotEqual(a.Id, b.Id);
        Assert.NotEqual("", a.Id);
    }

    // ---------------------------------------------------------------- Action-kind capability matrix

    [Theory]
    [InlineData(ActionKind.Application, true, true, true, true, false)]
    [InlineData(ActionKind.File, false, false, false, false, false)]
    [InlineData(ActionKind.Folder, false, false, false, false, false)]
    [InlineData(ActionKind.Url, false, false, false, false, false)]
    [InlineData(ActionKind.PowerShellScript, false, false, true, true, true)]
    [InlineData(ActionKind.BatchScript, false, false, true, true, true)]
    [InlineData(ActionKind.Command, false, false, true, false, true)]
    [InlineData(ActionKind.Comment, false, false, false, false, false)]
    public void ActionKindExtensions_DescribeWhichOptionsEachKindSupports(
        ActionKind kind, bool placement, bool ifRunning, bool workingDirectory, bool arguments, bool hidden)
    {
        Assert.Equal(placement, kind.SupportsWindowPlacement());
        Assert.Equal(ifRunning, kind.SupportsIfRunning());
        Assert.Equal(workingDirectory, kind.SupportsWorkingDirectory());
        Assert.Equal(arguments, kind.SupportsArguments());
        Assert.Equal(hidden, kind.SupportsHidden());
    }

    // ---------------------------------------------------------------- JSON persistence contract

    [Fact]
    public void JsonDefaults_RoundTrip_PreservesEditableSettingsAndEnumNames()
    {
        var settings = CoreTestData.ValidSettings();
        settings.DisplayLabels["DISPLAY1"] = "Main";
        settings.Environments[0].Actions[0].IfRunning = ExistingWindowBehavior.ReuseExisting;

        var json = JsonSerializer.Serialize(settings, JsonDefaults.Options);

        Assert.Contains("\"PowerShellScript\"", json);
        Assert.Contains("\"ReuseExisting\"", json);
        Assert.Contains("\"DisplayLabels\"", json);

        var back = JsonSerializer.Deserialize<AppSettings>(json, JsonDefaults.Options);
        Assert.NotNull(back);
        Assert.Equal("Work", back!.Environments[0].Name);
        Assert.Equal(2, back.Environments[0].ClapCount);
        Assert.Equal(8, back.Environments[0].Actions.Count);
        Assert.Equal(ActionKind.Command, back.Environments[0].Actions.Single(a => a.Name == "Command").Kind);
        Assert.Equal(ExistingWindowBehavior.ReuseExisting, back.Environments[0].Actions[0].IfRunning);
        Assert.Equal(0.5, back.Environments[0].Actions[0].Placement!.Width);
        Assert.Equal("DISPLAY1", back.Environments[0].Actions[0].Placement!.DisplayId);
        Assert.Equal("Main", back.DisplayLabels["DISPLAY1"]);
        Assert.Equal("open chrome", back.QuickTargets[0].VoicePhrases[0]);
        Assert.Equal(json, JsonSerializer.Serialize(back, JsonDefaults.Options));
    }

    [Fact]
    public void JsonDefaults_ReadsHandEditedJson_WithCommentsTrailingCommasAndCamelCase()
    {
        const string json = """
            {
              // Settings edited by hand in Notepad.
              "schemaVersion": 1,
              "trigger": { "hotkey": "Ctrl+Alt+Space", "clapSensitivity": 0.6, },
              "environments": [
                {
                  "name": "Work",
                  "voicePhrases": ["start work",],
                  "clapCount": 2,
                  "actions": [
                    { "name": "Run", "kind": "Command", "target": "echo hi", "ifRunning": "LaunchNew", },
                  ],
                },
              ],
            }
            """;

        var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonDefaults.Options);

        Assert.NotNull(settings);
        Assert.Single(settings!.Environments);
        Assert.Equal("Work", settings.Environments[0].Name);
        Assert.Equal(2, settings.Environments[0].ClapCount);
        Assert.Equal("start work", settings.Environments[0].VoicePhrases[0]);
        Assert.Equal(ActionKind.Command, settings.Environments[0].Actions[0].Kind);
        Assert.Equal("echo hi", settings.Environments[0].Actions[0].Target);
        Assert.True(settings.Environments[0].Actions[0].Enabled);
        Assert.Equal(ExistingWindowBehavior.LaunchNew, settings.Environments[0].Actions[0].IfRunning);
        Assert.Equal(0.6, settings.Trigger.ClapSensitivity);
        Assert.Equal("Ctrl+Alt+Space", settings.Trigger.Hotkey);
        Assert.Empty(settings.QuickTargets);
        Assert.Empty(TriggerValidator.Validate(settings));
    }

    [Fact]
    public void JsonDefaults_EmptyObject_UsesDefaultsAndValidates()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("{}", JsonDefaults.Options);

        Assert.NotNull(settings);
        Assert.Empty(settings!.Environments);
        Assert.Empty(settings.QuickTargets);
        Assert.Empty(TriggerValidator.Validate(settings));
    }

    [Fact]
    public void DeepClone_CopiesEverythingAndIsIndependentOfTheOriginal()
    {
        var original = CoreTestData.ValidSettings();
        var clone = original.DeepClone();

        Assert.Equal(
            JsonSerializer.Serialize(original, JsonDefaults.Options),
            JsonSerializer.Serialize(clone, JsonDefaults.Options));

        clone.Environments[0].Name = "Changed";
        clone.Environments[0].VoicePhrases.Add("another phrase");
        clone.Environments[0].Actions[0].Target = "changed.exe";
        clone.Environments[0].Actions[0].Placement!.Width = 0.1;
        clone.QuickTargets[0].VoicePhrases.Clear();
        clone.Trigger.ClapSensitivity = 0.1;

        Assert.Equal("Work", original.Environments[0].Name);
        Assert.Equal("start work", Assert.Single(original.Environments[0].VoicePhrases));
        Assert.Equal(CoreTestData.NotepadPath, original.Environments[0].Actions[0].Target);
        Assert.Equal(0.5, original.Environments[0].Actions[0].Placement!.Width);
        Assert.Single(original.QuickTargets[0].VoicePhrases);
        Assert.Equal(0.6, original.Trigger.ClapSensitivity);
    }

    [Fact]
    public void DeepClone_OfDefaultSettings_StillHasNoPresetEnvironments()
    {
        var clone = new AppSettings().DeepClone();

        Assert.NotNull(clone);
        Assert.Empty(clone.Environments);
        Assert.Empty(clone.QuickTargets);
    }
}
