using IronManEnv.Core;
using IronManEnv.UI;
using Xunit;

namespace IronManEnv.Tests.UI;

public sealed class UiHelpersTests
{
    [Fact]
    public void PhraseText_Parse_trims_drops_blank_lines_and_accepts_arabic_and_english()
    {
        const string text = "  start work  \r\n\r\n ابدأ العمل \n  Open  Chrome\t\n\n  فتح المتصفح  \r";

        var phrases = PhraseText.Parse(text);

        Assert.Equal(new[] { "start work", "ابدأ العمل", "Open  Chrome", "فتح المتصفح" }, phrases);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \r\n\t\n  ")]
    public void PhraseText_Parse_returns_an_empty_list_for_blank_text(string? text)
    {
        Assert.Empty(PhraseText.Parse(text));
    }

    [Fact]
    public void PhraseText_Parse_handles_bare_carriage_returns_and_preserves_internal_spaces()
    {
        Assert.Equal(new[] { "one", "two  words", "three" }, PhraseText.Parse("one\rtwo  words\rthree"));
    }

    [Fact]
    public void PhraseText_Join_and_Parse_roundtrip_unicode_phrases()
    {
        var phrases = new[] { "open browser", "افتح المتصفح", "mix English و عربي", "UPPER lower" };

        var joined = PhraseText.Join(phrases);

        Assert.Equal(string.Join(Environment.NewLine, phrases), joined);
        Assert.Equal(phrases, PhraseText.Parse(joined));
        Assert.Equal("", PhraseText.Join(null));
        Assert.Equal("", PhraseText.Join(Array.Empty<string>()));
        Assert.Empty(PhraseText.Parse(PhraseText.Join(Array.Empty<string>())));
    }

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(0.004, 0)]
    [InlineData(0.005, 1)]
    [InlineData(0.25, 25)]
    [InlineData(0.5, 50)]
    [InlineData(0.999, 100)]
    [InlineData(1.0, 100)]
    [InlineData(42.0, 42)]
    [InlineData(99.4, 99)]
    [InlineData(100.0, 100)]
    [InlineData(150.0, 100)]
    [InlineData(-1.0, 0)]
    public void ProgressMath_normalizes_fraction_and_percent_scales(double reported, int expectedPercent)
    {
        Assert.Equal(expectedPercent, ProgressMath.ToPercent(reported));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ProgressMath_never_throws_for_non_finite_reports(double reported)
    {
        Assert.Equal(0, ProgressMath.ToPercent(reported));
    }

    [Fact]
    public void ActionKindText_labels_cover_every_kind_and_stay_distinct()
    {
        var labels = Enum.GetValues<ActionKind>().Select(ActionKindText.Label).ToList();

        Assert.Equal(labels.Count, labels.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(labels, label => Assert.False(string.IsNullOrWhiteSpace(label)));
        Assert.Equal("Application", ActionKindText.Label(ActionKind.Application));
        Assert.Equal("URL", ActionKindText.Label(ActionKind.Url));
        Assert.Equal("PowerShell script", ActionKindText.Label(ActionKind.PowerShellScript));
        Assert.Equal("Batch script", ActionKindText.Label(ActionKind.BatchScript));
        Assert.Equal("Comment", ActionKindText.Label(ActionKind.Comment));
        Assert.Equal("999", ActionKindText.Label((ActionKind)999));
    }

    [Fact]
    public void Target_hints_exist_for_every_kind_and_describe_the_comment_kind()
    {
        foreach (var kind in Enum.GetValues<ActionKind>())
        {
            Assert.False(string.IsNullOrWhiteSpace(ActionKindText.TargetHint(kind)), $"No hint for {kind}.");
        }

        Assert.Contains("never runs", ActionKindText.TargetHint(ActionKind.Comment), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("https://", ActionKindText.TargetHint(ActionKind.Url));
        Assert.Contains(".ps1", ActionKindText.TargetHint(ActionKind.PowerShellScript));
        Assert.Contains(".bat", ActionKindText.TargetHint(ActionKind.BatchScript));
    }

    [Fact]
    public void Command_hint_says_the_whole_powershell_command_goes_in_target_and_arguments_are_unused()
    {
        var hint = ActionKindText.TargetHint(ActionKind.Command);

        Assert.Contains("Windows PowerShell 5.1", hint);
        Assert.Contains("Target", hint);
        Assert.Contains("Arguments is not used", hint);
        Assert.DoesNotContain("Use Arguments", hint, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Command line to run", hint, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Existing_window_labels_keep_the_core_enum_names()
    {
        Assert.StartsWith("LaunchNew", ActionKindText.ExistingWindowLabel(ExistingWindowBehavior.LaunchNew));
        Assert.StartsWith("ReuseExisting", ActionKindText.ExistingWindowLabel(ExistingWindowBehavior.ReuseExisting));
        Assert.Contains("new", ActionKindText.ExistingWindowDescription(ExistingWindowBehavior.LaunchNew), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("existing", ActionKindText.ExistingWindowDescription(ExistingWindowBehavior.ReuseExisting), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Missing_display_descriptions_distinguish_cancel_from_launch_available()
    {
        var cancel = ActionKindText.MissingDisplayDescription(MissingDisplayBehavior.CancelIfMissing);
        var launch = ActionKindText.MissingDisplayDescription(MissingDisplayBehavior.LaunchAvailable);

        Assert.Contains("cancel", cancel, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("skip", launch, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(cancel, launch);
    }

    [Fact]
    public void Placement_status_reports_layout_state_for_the_action_list()
    {
        var displays = new[]
        {
            new DisplayInfo { Id = "acer", Label = "Acer", X = 1920, Y = 0, Width = 2560, Height = 1440 },
            new DisplayInfo { Id = "dell", Label = "", MonitorName = "Dell U2720Q", X = 0, Y = 0, Width = 1920, Height = 1080, IsPrimary = true }
        };

        var application = new EnvironmentAction
        {
            Kind = ActionKind.Application,
            Placement = new WindowPlacement { DisplayId = "acer", X = 0.1, Y = 0.1, Width = 0.5, Height = 0.333, State = PlacementState.Normal }
        };

        Assert.Equal("Acer · 50×33%", ActionKindText.PlacementStatus(application, displays));

        application.Placement!.State = PlacementState.Maximized;
        Assert.Equal("Acer · 50×33% · max", ActionKindText.PlacementStatus(application, displays));

        application.Placement!.State = PlacementState.Minimized;
        Assert.Equal("Acer · 50×33% · min", ActionKindText.PlacementStatus(application, displays));

        application.Placement!.DisplayId = "dell";
        Assert.Equal("Dell U2720Q · 50×33% · min", ActionKindText.PlacementStatus(application, displays));

        application.Placement = null;
        Assert.Equal("Not in layout", ActionKindText.PlacementStatus(application, displays));

        var file = new EnvironmentAction { Kind = ActionKind.File, Placement = null };
        Assert.Equal("—", ActionKindText.PlacementStatus(file, displays));
    }

    [Fact]
    public void Placement_status_warns_for_missing_and_blank_displays()
    {
        var displays = new[]
        {
            new DisplayInfo { Id = "acer", Label = "Acer", Width = 2560, Height = 1440 }
        };
        var action = new EnvironmentAction
        {
            Kind = ActionKind.Application,
            Placement = new WindowPlacement { DisplayId = "gone", Width = 0.5, Height = 0.5 }
        };

        var missing = ActionKindText.PlacementStatus(action, displays);
        Assert.StartsWith("⚠", missing);
        Assert.Contains("not connected", missing);

        action.Placement!.DisplayId = "  ";
        var blank = ActionKindText.PlacementStatus(action, displays);
        Assert.StartsWith("⚠", blank);
        Assert.Contains("no display", blank);

        // With no detected displays at all, a saved placement is still flagged as unavailable.
        var none = ActionKindText.PlacementStatus(action, Array.Empty<DisplayInfo>());
        Assert.StartsWith("⚠", none);
    }

    [Fact]
    public void Placement_status_never_uses_the_current_culture_for_numbers()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            var displays = new[] { new DisplayInfo { Id = "d", Label = "Display D", Width = 1920, Height = 1080 } };
            var action = new EnvironmentAction
            {
                Kind = ActionKind.Application,
                Placement = new WindowPlacement { DisplayId = "d", Width = 0.5, Height = 0.25 }
            };

            Assert.Equal("Display D · 50×25%", ActionKindText.PlacementStatus(action, displays));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }
}
