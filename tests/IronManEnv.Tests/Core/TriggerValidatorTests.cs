using IronManEnv.Core;
using Xunit;
using static IronManEnv.Tests.Core.CoreTestData;

namespace IronManEnv.Tests.Core;

public class TriggerValidatorTests
{
    // ---------------------------------------------------------------- Baseline / defaults

    [Fact]
    public void EmptyDefaults_ValidateWithZeroErrors_AndContainNoPresetEnvironments()
    {
        var settings = new AppSettings();

        Assert.Empty(settings.Environments);
        Assert.Empty(settings.QuickTargets);
        Assert.Null(new EnvironmentProfile().ClapCount); // clap is opt-in, not a silent "0 claps" trigger
        Assert.Empty(TriggerValidator.Validate(settings));
    }

    [Fact]
    public void FullyPopulatedValidSettings_ValidateWithZeroErrors()
    {
        Assert.Empty(TriggerValidator.Validate(ValidSettings()));
    }

    [Fact]
    public void NullSettings_ReportsMissingSettingsError()
    {
        var errors = TriggerValidator.Validate(null!);

        Assert.Single(errors);
        Assert.Contains("Settings are missing.", errors[0]);
    }

    [Fact]
    public void NullEnvironmentsCollection_ReportsErrorWithoutThrowing()
    {
        var settings = ValidSettings();
        settings.Environments = null!;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("Environments collection is missing.", errors[0]);
    }

    [Fact]
    public void NullQuickTargetsCollection_ReportsErrorWithoutThrowing()
    {
        var settings = ValidSettings();
        settings.QuickTargets = null!;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("Quick targets collection is missing.", errors[0]);
    }

    // ---------------------------------------------------------------- Trigger settings

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Hotkey_CannotBeBlank(string hotkey)
    {
        var settings = ValidSettings();
        settings.Trigger.Hotkey = hotkey;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("Global shortcut cannot be empty.", errors[0]);
    }

    [Theory]
    [InlineData("auto", false)]
    [InlineData("en", false)]
    [InlineData("ar", false)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    public void WhisperLanguage_CannotBeBlank(string language, bool expectError)
    {
        var settings = ValidSettings();
        settings.Trigger.WhisperLanguage = language;

        var errors = TriggerValidator.Validate(settings);

        Assert.Equal(expectError ? 1 : 0, errors.Count);
        if (expectError) Assert.Contains("Speech language cannot be empty", errors[0]);
    }

    public static IEnumerable<object[]> TriggerIntegerBounds()
    {
        // field, value, isInvalid
        foreach (var (field, low, high) in new[]
                 {
                     (nameof(TriggerSettings.ArmedTimeoutMs), 2000, 60_000),
                     (nameof(TriggerSettings.ClapFinalizeDelayMs), 250, 3000),
                     (nameof(TriggerSettings.ClapMinIntervalMs), 80, 600),
                     (nameof(TriggerSettings.SpeechEndSilenceMs), 250, 3000),
                     (nameof(TriggerSettings.SpeechMinDurationMs), 50, 1500)
                 })
        {
            yield return new object[] { field, low - 1, true };
            yield return new object[] { field, low, false };
            yield return new object[] { field, high, false };
            yield return new object[] { field, high + 1, true };
        }
    }

    [Theory]
    [MemberData(nameof(TriggerIntegerBounds))]
    public void TriggerIntegerSetting_RespectsInclusiveBounds(string field, int value, bool expectError)
    {
        var settings = ValidSettings();
        var trigger = settings.Trigger;
        switch (field)
        {
            case nameof(TriggerSettings.ArmedTimeoutMs): trigger.ArmedTimeoutMs = value; break;
            case nameof(TriggerSettings.ClapFinalizeDelayMs): trigger.ClapFinalizeDelayMs = value; break;
            case nameof(TriggerSettings.ClapMinIntervalMs): trigger.ClapMinIntervalMs = value; break;
            case nameof(TriggerSettings.SpeechEndSilenceMs): trigger.SpeechEndSilenceMs = value; break;
            case nameof(TriggerSettings.SpeechMinDurationMs): trigger.SpeechMinDurationMs = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(field), field, "Unmapped trigger setting");
        }

        var errors = TriggerValidator.Validate(settings);

        Assert.Equal(expectError ? 1 : 0, errors.Count);
    }

    [Theory]
    [InlineData(-1.0, true)]
    [InlineData(0.0, true)]
    [InlineData(0.049, true)]
    [InlineData(0.05, false)]
    [InlineData(0.6, false)]
    [InlineData(1.0, false)]
    [InlineData(1.001, true)]
    public void ClapSensitivity_RespectsInclusiveBounds(double value, bool expectError)
    {
        var settings = ValidSettings();
        settings.Trigger.ClapSensitivity = value;

        var errors = TriggerValidator.Validate(settings);

        Assert.Equal(expectError ? 1 : 0, errors.Count);
        if (expectError) Assert.Contains("Clap sensitivity", errors[0]);
    }

    // ---------------------------------------------------------------- Quick targets

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void QuickTarget_RequiresAName(string name)
    {
        var settings = ValidSettings();
        settings.QuickTargets[0].Name = name;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("A quick target needs a name.", errors[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void QuickTarget_RequiresAProgramPath(string path)
    {
        var settings = ValidSettings();
        settings.QuickTargets[0].TargetPath = path;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("program path cannot be empty", errors[0]);
    }

    [Fact]
    public void QuickTarget_RequiresAtLeastOneVoicePhrase()
    {
        var settings = ValidSettings();
        settings.QuickTargets[0].VoicePhrases = new List<string>();

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("add at least one voice phrase", errors[0]);
    }

    [Fact]
    public void QuickTarget_DuplicateId_IsRejected()
    {
        var settings = ValidSettings();
        settings.QuickTargets.Add(Quick("q-chrome", "Other", "other phrase"));

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("duplicate ID", errors[0]);
    }

    [Theory]
    [InlineData("!!!")]
    [InlineData("   ")]
    public void QuickTarget_PhraseEmptyAfterNormalization_IsRejected(string phrase)
    {
        var settings = ValidSettings();
        settings.QuickTargets[0].VoicePhrases = new List<string> { phrase };

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("empty after normalization", errors[0]);
    }

    // ---------------------------------------------------------------- Voice phrase collisions

    [Theory]
    [InlineData("open chrome")]
    [InlineData("OPEN CHROME")]
    [InlineData("  open   chrome  ")]
    [InlineData("Open, Chrome!")]
    public void VoicePhrase_DuplicateWithinOneOwner_IsRejected(string duplicate)
    {
        var settings = ValidSettings();
        settings.QuickTargets[0].VoicePhrases.Add(duplicate);

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("listed more than once", errors[0]);
    }

    [Fact]
    public void VoicePhrase_DuplicateAcrossTwoQuickTargets_IsRejected()
    {
        var settings = ValidSettings();
        settings.QuickTargets.Add(Quick("q-other", "Other", "OPEN CHROME!"));

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("assigned to both 'Chrome' and 'Other'", errors[0]);
    }

    [Fact]
    public void VoicePhrase_DuplicateAcrossQuickTargetAndEnvironment_IsRejected()
    {
        var settings = ValidSettings();
        settings.Environments[0].VoicePhrases.Add("Open Chrome!");

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("assigned to both 'Chrome' and 'Work'", errors[0]);
    }

    [Fact]
    public void VoicePhrase_DuplicateAcrossTwoEnvironments_IsRejected()
    {
        var settings = ValidSettings();
        settings.Environments[1].VoicePhrases = new List<string> { "START WORK." };

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("assigned to both 'Work' and 'Dev'", errors[0]);
    }

    [Fact]
    public void VoicePhrase_DuplicateAfterArabicNormalization_IsRejected()
    {
        var settings = ValidSettings();
        settings.Environments[0].VoicePhrases = new List<string> { "افتح كروم" };
        settings.Environments[1].VoicePhrases = new List<string> { "اِفْتَحْ كَرُوم" };

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("assigned to both 'Work' and 'Dev'", errors[0]);
    }

    [Fact]
    public void VoicePhrase_DuplicateWithinOneEnvironment_AfterArabicNormalization_IsRejected()
    {
        var settings = ValidSettings();
        settings.Environments[0].VoicePhrases = new List<string> { "افتح كروم", "أفتح كروم؟" };

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("listed more than once", errors[0]);
    }

    [Fact]
    public void VoicePhrase_OnePhraseContainedInAnother_IsAllowed_BecauseMatcherResolvesLongest()
    {
        var settings = ValidSettings();
        settings.QuickTargets[0].VoicePhrases = new List<string> { "open" };
        settings.Environments[1].VoicePhrases = new List<string> { "open chrome" };

        Assert.Empty(TriggerValidator.Validate(settings));
    }

    // ---------------------------------------------------------------- Environments

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Environment_RequiresAName(string name)
    {
        var settings = ValidSettings();
        settings.Environments[1].Name = name;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("An environment needs a name.", errors[0]);
    }

    [Theory]
    [InlineData("work")]
    [InlineData("WORK")]
    [InlineData("  Work  ")]
    public void Environment_DuplicateNameIgnoringCaseAndOuterWhitespace_IsRejected(string duplicateName)
    {
        var settings = ValidSettings();
        settings.Environments[1].Name = duplicateName;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("used more than once", errors[0]);
    }

    [Fact]
    public void Environment_DuplicateId_IsRejected()
    {
        var settings = ValidSettings();
        settings.Environments[1].Id = "env-work";

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("duplicate ID", errors[0]);
    }

    [Fact]
    public void Environment_WithoutVoicePhraseOrClapCount_IsRejected()
    {
        var settings = ValidSettings();
        settings.Environments[1].VoicePhrases.Clear();
        settings.Environments[1].ClapCount = null;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("add a voice phrase, a clap count, or both", errors[0]);
    }

    [Fact]
    public void Environment_WithClapCountOnly_IsValid()
    {
        var settings = ValidSettings();
        settings.Environments[1].VoicePhrases.Clear();
        settings.Environments[1].ClapCount = 4;

        Assert.Empty(TriggerValidator.Validate(settings));
    }

    [Fact]
    public void Environment_WithVoicePhraseOnly_IsValid()
    {
        var settings = ValidSettings();
        settings.Environments[0].ClapCount = null;

        Assert.Empty(TriggerValidator.Validate(settings));
    }

    [Theory]
    [InlineData(-5, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(20, false)]
    [InlineData(21, true)]
    public void Environment_ClapCountRespectsInclusiveBounds(int clapCount, bool expectError)
    {
        var settings = ValidSettings();
        settings.Environments[1].ClapCount = clapCount; // env-work already uses 2, so 1/20 stay unique

        var errors = TriggerValidator.Validate(settings);

        Assert.Equal(expectError ? 1 : 0, errors.Count);
        if (expectError) Assert.Contains("clap count must be between 1 and 20", errors[0]);
    }

    [Fact]
    public void Environment_DuplicateClapCountAcrossTwoEnvironments_IsRejected()
    {
        var settings = ValidSettings();
        settings.Environments[1].ClapCount = 2; // env-work already uses 2

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("Clap count 2 is assigned to both 'Work' and 'Dev'", errors[0]);
    }

    [Fact]
    public void Environment_UnknownMissingDisplayBehavior_IsRejected()
    {
        var settings = ValidSettings();
        settings.Environments[0].MissingDisplayBehavior = (MissingDisplayBehavior)99;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("unknown missing-display behavior", errors[0]);
    }

    [Theory]
    [InlineData(MissingDisplayBehavior.CancelIfMissing)]
    [InlineData(MissingDisplayBehavior.LaunchAvailable)]
    public void Environment_BothMissingDisplayBehaviors_AreAccepted(MissingDisplayBehavior behavior)
    {
        var settings = ValidSettings();
        settings.Environments[0].MissingDisplayBehavior = behavior;

        Assert.Empty(TriggerValidator.Validate(settings));
    }

    [Fact]
    public void Environment_NullActionsCollection_IsReportedWithoutThrowing()
    {
        var settings = ValidSettings();
        settings.Environments[0].Actions = null!;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("actions collection is missing", errors[0]);
    }

    // ---------------------------------------------------------------- Action basics

    [Fact]
    public void Action_RequiresAName()
    {
        var settings = ValidSettings();
        settings.Environments[1].Actions[0].Name = "  ";

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("every action needs a name", errors[0]);
    }

    [Theory]
    [InlineData(ActionKind.Application)]
    [InlineData(ActionKind.File)]
    [InlineData(ActionKind.Folder)]
    [InlineData(ActionKind.Url)]
    [InlineData(ActionKind.PowerShellScript)]
    [InlineData(ActionKind.BatchScript)]
    [InlineData(ActionKind.Command)]
    public void Action_NonCommentKinds_RequireATarget(ActionKind kind)
    {
        var settings = ValidSettings();
        var action = settings.Environments[1].Actions[0];
        action.Kind = kind;
        action.Target = "   ";

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("target cannot be empty", errors[0]);
    }

    [Fact]
    public void Action_Comment_DoesNotRequireATarget()
    {
        var settings = ValidSettings();
        settings.Environments[1].Actions.Add(new EnvironmentAction
        {
            Id = "note-1",
            Name = "Reminder",
            Kind = ActionKind.Comment,
            Target = "  anything, or nothing  "
        });

        Assert.Empty(TriggerValidator.Validate(settings));
    }

    [Fact]
    public void Action_Comment_StillRequiresAName()
    {
        var settings = ValidSettings();
        settings.Environments[1].Actions.Add(new EnvironmentAction
        {
            Id = "note-1",
            Name = "   ",
            Kind = ActionKind.Comment,
            Target = ""
        });

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("every action needs a name", errors[0]);
    }

    [Fact]
    public void Action_DuplicateIdInsideOneEnvironment_IsRejected()
    {
        var settings = ValidSettings();
        settings.Environments[0].Actions.Add(new EnvironmentAction
        {
            Id = "a-app", // already used by the Application action in env-work
            Name = "Second action with the same id",
            Kind = ActionKind.Command,
            Target = "echo hi"
        });

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("duplicate action ID inside the environment", errors[0]);
    }

    [Fact]
    public void Action_UnknownKind_IsRejected()
    {
        var settings = ValidSettings();
        settings.Environments[1].Actions[0].Kind = (ActionKind)999;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("unknown action type", errors[0]);
    }

    [Theory]
    [InlineData(ExistingWindowBehavior.LaunchNew)]
    [InlineData(ExistingWindowBehavior.ReuseExisting)]
    public void Action_BothAlreadyRunningBehaviors_AreAccepted(ExistingWindowBehavior behavior)
    {
        var settings = ValidSettings();
        settings.Environments[1].Actions[0].IfRunning = behavior;

        Assert.Empty(TriggerValidator.Validate(settings));
    }

    [Fact]
    public void Action_UnknownAlreadyRunningBehavior_IsRejected()
    {
        var settings = ValidSettings();
        settings.Environments[1].Actions[0].IfRunning = (ExistingWindowBehavior)7;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("unknown already-running behavior", errors[0]);
    }

    // ---------------------------------------------------------------- Targets and arbitrary commands

    [Theory]
    [InlineData("http://example.com")]
    [InlineData("https://example.com/path?q=1#section")]
    [InlineData("HTTPS://EXAMPLE.COM/Upper")]
    [InlineData("http://localhost:8080/x")]
    public void Action_Url_AcceptsHttpAndHttps(string url)
    {
        var settings = ValidSettings();
        settings.Environments[1].Actions[0] = MakeAction("a-site", "Site", ActionKind.Url, url);

        Assert.Empty(TriggerValidator.Validate(settings));
    }

    [Theory]
    [InlineData("ftp://example.com/file")]
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("mailto:someone@example.com")]
    [InlineData("chrome://settings")]
    [InlineData("ms-settings:display")]
    [InlineData("example.com")]
    [InlineData(@"C:\Docs\notes.txt")]
    [InlineData("http://")]
    [InlineData("not a url")]
    public void Action_Url_RejectsOtherSchemesAndNonUrls(string target)
    {
        var settings = ValidSettings();
        settings.Environments[1].Actions[0] = MakeAction("a-site", "Site", ActionKind.Url, target);

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("URL must start with http:// or https://", errors[0]);
    }

    [Theory]
    [InlineData("echo hello")]
    [InlineData("echo hello && whoami")]
    [InlineData("powershell -NoProfile -Command \"Write-Host 'hi' | Out-File 'C:\\temp\\x.txt'\"")]
    [InlineData("cmd /c dir /s /b")]
    public void Action_Command_AcceptsArbitraryCommands(string target)
    {
        var settings = ValidSettings();
        settings.Environments[1].Actions[0] = MakeAction("a-cmd", "Arbitrary", ActionKind.Command, target);

        Assert.Empty(TriggerValidator.Validate(settings));
    }

    [Theory]
    [InlineData("Get-ChildItem -Force | Where-Object { $_.Length -gt 0 }")]
    [InlineData(@"C:\Scripts\my script.ps1")]
    public void Action_PowerShellScript_AcceptsInlineCodeOrAScriptPath(string target)
    {
        var settings = ValidSettings();
        settings.Environments[1].Actions[0] = MakeAction("a-ps", "PowerShell", ActionKind.PowerShellScript, target);

        Assert.Empty(TriggerValidator.Validate(settings));
    }

    [Fact]
    public void Action_ApplicationWithArgumentsAndWorkingDirectory_IsAccepted()
    {
        var settings = ValidSettings();
        var action = settings.Environments[1].Actions[0];
        action.Target = @"C:\Program Files\Some App\app.exe";
        action.Arguments = "--profile \"work\" --flag";
        action.WorkingDirectory = @"C:\Projects\My Work";

        Assert.Empty(TriggerValidator.Validate(settings));
    }

    // ---------------------------------------------------------------- Window placement

    public static IEnumerable<object[]> NonApplicationKinds()
    {
        yield return new object[] { ActionKind.File, @"C:\Docs\notes.txt" };
        yield return new object[] { ActionKind.Folder, @"C:\Docs" };
        yield return new object[] { ActionKind.Url, "https://example.com" };
        yield return new object[] { ActionKind.PowerShellScript, "Get-Date" };
        yield return new object[] { ActionKind.BatchScript, @"C:\Scripts\start.bat" };
        yield return new object[] { ActionKind.Command, "echo hello" };
    }

    [Theory]
    [MemberData(nameof(NonApplicationKinds))]
    public void Action_Placement_IsOnlyAllowedForApplicationKind(ActionKind kind, string target)
    {
        var settings = ValidSettings();
        settings.Environments[1].Actions[0] = new EnvironmentAction
        {
            Id = "a-other",
            Name = "Other",
            Kind = kind,
            Target = target,
            Placement = Placement(Display1, 0, 0, 0.5, 0.5)
        };

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("window placement is only valid for Application actions", errors[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Action_Placement_RequiresADisplay(string displayId)
    {
        var settings = ValidSettings();
        settings.Environments[0].Actions[0].Placement!.DisplayId = displayId;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("choose a display for the window", errors[0]);
    }

    public static IEnumerable<object[]> PlacementBounds()
    {
        // x, y, width, height, isInvalid
        yield return new object[] { 0.0, 0.0, 1.0, 1.0, false };   // full display
        yield return new object[] { 0.5, 0.0, 0.5, 1.0, false };   // right half
        yield return new object[] { 0.5, 0.5, 0.5, 0.5, false };   // bottom-right quadrant
        yield return new object[] { 0.25, 0.25, 0.5, 0.5, false }; // centred
        yield return new object[] { 0.0, 0.0, 0.02, 0.02, false }; // minimum-sized window

        yield return new object[] { -0.01, 0.0, 0.5, 0.5, true };
        yield return new object[] { 0.0, -0.01, 0.5, 0.5, true };
        yield return new object[] { 1.01, 0.0, 0.1, 0.1, true };
        yield return new object[] { 0.0, 1.01, 0.1, 0.1, true };
        yield return new object[] { 0.0, 0.0, 0.0, 0.5, true };
        yield return new object[] { 0.0, 0.0, -0.1, 0.5, true };
        yield return new object[] { 0.0, 0.0, 1.1, 0.5, true };
        yield return new object[] { 0.0, 0.0, 0.5, 0.0, true };
        yield return new object[] { 0.0, 0.0, 0.5, 1.1, true };
        yield return new object[] { 0.6, 0.0, 0.5, 0.5, true };   // X + Width > 1
        yield return new object[] { 0.0, 0.6, 0.5, 0.5, true };   // Y + Height > 1
        yield return new object[] { 0.5, 0.5, 0.6, 0.6, true };   // both overflow
        yield return new object[] { 1.0, 0.0, 0.1, 0.1, true };   // starts at right edge and still has width
    }

    [Theory]
    [MemberData(nameof(PlacementBounds))]
    public void Action_Placement_MustStayInsideDisplay(double x, double y, double width, double height, bool isInvalid)
    {
        var settings = ValidSettings();
        settings.Environments[0].Actions[0].Placement = Placement(Display1, x, y, width, height);

        var errors = TriggerValidator.Validate(settings);

        Assert.Equal(isInvalid ? 1 : 0, errors.Count);
        if (isInvalid) Assert.Contains("window placement must stay inside its display", errors[0]);
    }

    [Theory]
    [InlineData(PlacementState.Normal)]
    [InlineData(PlacementState.Maximized)]
    [InlineData(PlacementState.Minimized)]
    public void Action_Placement_AllStatesAreAccepted(PlacementState state)
    {
        var settings = ValidSettings();
        settings.Environments[0].Actions[0].Placement!.State = state;

        Assert.Empty(TriggerValidator.Validate(settings));
    }

    [Fact]
    public void Action_Placement_UnknownStateIsRejected()
    {
        var settings = ValidSettings();
        settings.Environments[0].Actions[0].Placement!.State = (PlacementState)42;

        var errors = TriggerValidator.Validate(settings);

        Assert.Single(errors);
        Assert.Contains("unknown window state", errors[0]);
    }

    // ---------------------------------------------------------------- Scale / no cap

    [Fact]
    public void ManyEnvironmentsAndQuickTargets_AreNotCapped()
    {
        var settings = ValidSettings();
        for (var i = 0; i < 60; i++)
        {
            var env = Env($"env-extra-{i}", $"Extra {i}", null, $"extra phrase {i}");
            env.Actions.Add(AppAction($"a-extra-{i}", "Notepad"));
            settings.Environments.Add(env);
            settings.QuickTargets.Add(Quick($"q-extra-{i}", $"Quick {i}", $"quick phrase {i}"));
        }

        Assert.Empty(TriggerValidator.Validate(settings));

        // The matcher still resolves the right target among the many environments / quick targets.
        var matcher = new CommandMatcher();
        Assert.Equal("env-extra-42", matcher.MatchSpeech("extra phrase 42", settings)!.TargetId);
        Assert.Equal("q-extra-17", matcher.MatchSpeech("quick phrase 17", settings)!.TargetId);
    }

    // ---------------------------------------------------------------- Accumulation

    [Fact]
    public void MultipleIndependentProblems_AreAllReported()
    {
        var settings = ValidSettings();
        settings.Trigger.ArmedTimeoutMs = 100;                                             // 1: timeout
        settings.Trigger.ClapSensitivity = 5;                                              // 2: sensitivity
        settings.QuickTargets[0].Name = "";                                                // 3: quick name
        settings.Environments[0].Actions.Single(a => a.Kind == ActionKind.Url).Target = "ftp://example.com"; // 4: URL scheme
        settings.Environments[1].Actions[0].Target = "";                                   // 5: empty target
        settings.Environments[1].Name = "work";                                            // 6: duplicate environment name
        settings.Environments[1].ClapCount = 2;                                            // 7: duplicate clap count

        var errors = TriggerValidator.Validate(settings);

        Assert.Contains(errors, e => e.Contains("Listening timeout", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Clap sensitivity", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("A quick target needs a name."));
        Assert.Contains(errors, e => e.Contains("URL must start with http:// or https://"));
        Assert.Contains(errors, e => e.Contains("target cannot be empty"));
        Assert.Contains(errors, e => e.Contains("used more than once"));
        Assert.Contains(errors, e => e.Contains("Clap count 2 is assigned to both"));
        Assert.Equal(7, errors.Count);
    }
}
