using IronManEnv.Core;
using Xunit;
using static IronManEnv.Tests.Core.CoreTestData;

namespace IronManEnv.Tests.Core;

public class CommandMatcherTests
{
    private readonly CommandMatcher _matcher = new();

    private static AppSettings OneQuick(string phrase = "open chrome", string id = "q-chrome", string name = "Chrome") =>
        new() { QuickTargets = new List<QuickTarget> { Quick(id, name, phrase) } };

    private static AppSettings OneEnv(string phrase = "start work", string id = "env-work", string name = "Work", int? claps = null) =>
        new() { Environments = new List<EnvironmentProfile> { Env(id, name, claps, phrase) } };

    // ---------------------------------------------------------------- English quick target

    [Fact]
    public void MatchSpeech_QuickTargetExact_ReturnsQuickTargetMatch()
    {
        var settings = new AppSettings { QuickTargets = new List<QuickTarget> { Quick("q-chrome", "Chrome", "Open Chrome") } };

        var match = _matcher.MatchSpeech("open chrome", settings);

        Assert.NotNull(match);
        Assert.Equal(TriggerKind.Voice, match!.Kind);
        Assert.Equal(CommandTargetKind.QuickTarget, match.TargetKind);
        Assert.Equal("q-chrome", match.TargetId);
        Assert.Equal("Chrome", match.DisplayName);
        Assert.Equal("Open Chrome", match.MatchedPhrase); // the phrase as the user configured it
        Assert.Equal("open chrome", match.Transcript);
        Assert.Null(match.ClapCount);
    }

    [Theory]
    [InlineData("OPEN CHROME")]
    [InlineData("  open   chrome  ")]
    [InlineData("Open, Chrome!")]
    [InlineData("...open chrome...")]
    [InlineData("Open\tChrome")]
    public void MatchSpeech_QuickTarget_IgnoresCasePunctuationAndSpacing(string transcript)
    {
        var match = _matcher.MatchSpeech(transcript, OneQuick("open chrome"));

        Assert.NotNull(match);
        Assert.Equal(CommandTargetKind.QuickTarget, match!.TargetKind);
        Assert.Equal("q-chrome", match.TargetId);
        Assert.Equal(transcript, match.Transcript); // raw transcript is preserved for diagnostics
    }

    // ---------------------------------------------------------------- English environment

    [Fact]
    public void MatchSpeech_EnvironmentExact_ReturnsEnvironmentMatch()
    {
        var settings = OneEnv("start work", "env-work", "Work", claps: 2);

        var match = _matcher.MatchSpeech("Start work.", settings);

        Assert.NotNull(match);
        Assert.Equal(TriggerKind.Voice, match!.Kind);
        Assert.Equal(CommandTargetKind.Environment, match.TargetKind);
        Assert.Equal("env-work", match.TargetId);
        Assert.Equal("Work", match.DisplayName);
        Assert.Equal("start work", match.MatchedPhrase);
        Assert.Equal("Start work.", match.Transcript);
        Assert.Null(match.ClapCount);
    }

    // ---------------------------------------------------------------- Arabic and mixed phrases

    [Theory]
    [InlineData("افتح كروم")]
    [InlineData("اِفْتَحْ كَرُوم")]
    [InlineData("أفتح كروم")]
    [InlineData("افتح كروم؟")]
    [InlineData("  افتح   كروم  ")]
    [InlineData("افْتَحْ كُرُوم،")]
    public void MatchSpeech_ArabicPhrase_MatchesNormalizedVariants(string transcript)
    {
        var settings = OneEnv("افتح كروم", "env-ar", "كروم");

        var match = _matcher.MatchSpeech(transcript, settings);

        Assert.NotNull(match);
        Assert.Equal(TriggerKind.Voice, match!.Kind);
        Assert.Equal(CommandTargetKind.Environment, match.TargetKind);
        Assert.Equal("env-ar", match.TargetId);
        Assert.Equal("افتح كروم", match.MatchedPhrase);
        Assert.Equal(transcript, match.Transcript);
        Assert.Null(match.ClapCount);
    }

    [Theory]
    [InlineData("open ورشة", "open ورشة")]
    [InlineData("OPEN, ورشة!", "open ورشة")]
    [InlineData("Open  ورشة؟", "open ورشة")]
    [InlineData("open الورشة", "open الورشة")]
    [InlineData("Open الورشه", "open الورشة")]
    [InlineData("open الورشة، الآن", "open الورشة")]
    public void MatchSpeech_MixedEnglishArabicPhrase_Matches(string transcript, string phrase)
    {
        var settings = OneEnv(phrase, "env-mix", "Mixed workspace");

        var match = _matcher.MatchSpeech(transcript, settings);

        Assert.NotNull(match);
        Assert.Equal(CommandTargetKind.Environment, match!.TargetKind);
        Assert.Equal("env-mix", match.TargetId);
        Assert.Equal(phrase, match.MatchedPhrase);
    }

    // ---------------------------------------------------------------- Phrases embedded in a sentence

    [Theory]
    [InlineData("deploy")]
    [InlineData("please deploy now")]
    [InlineData("deploy now")]
    [InlineData("now deploy")]
    [InlineData("please deploy.")]
    [InlineData("please, DEPLOY! now")]
    [InlineData("please (deploy) now")]
    public void MatchSpeech_PhraseEmbeddedInLongerSentence_Matches(string transcript)
    {
        var match = _matcher.MatchSpeech(transcript, OneQuick("deploy", "q-deploy", "Deploy"));

        Assert.NotNull(match);
        Assert.Equal("q-deploy", match!.TargetId);
        Assert.Equal("deploy", match.MatchedPhrase);
        Assert.Equal(transcript, match.Transcript);
    }

    [Fact]
    public void MatchSpeech_EmbeddedArabicPhrase_Matches()
    {
        var match = _matcher.MatchSpeech("لو سمحت افتح كروم دلوقتي", OneEnv("افتح كروم", "env-ar", "كروم"));

        Assert.NotNull(match);
        Assert.Equal("env-ar", match!.TargetId);
        Assert.Equal("افتح كروم", match.MatchedPhrase);
    }

    [Theory]
    [InlineData("reopen chrome")]
    [InlineData("xopen chrome")]
    [InlineData("re-open chrome")]
    [InlineData("opening chrome")]
    [InlineData("open chromes")]
    [InlineData("unopened chrome")]
    public void MatchSpeech_PhraseInsideALongerWord_DoesNotMatch(string transcript)
    {
        // A phrase must start and end on a normalized word boundary; a substring of a longer word is not a trigger.
        Assert.Null(_matcher.MatchSpeech(transcript, OneQuick("open chrome")));
    }

    // ---------------------------------------------------------------- Longest match and precedence

    [Fact]
    public void MatchSpeech_PrefersLongestEmbeddedPhrase()
    {
        var settings = new AppSettings
        {
            QuickTargets = new List<QuickTarget> { Quick("q-open", "Open only", "open") },
            Environments = new List<EnvironmentProfile> { Env("env-chrome", "Chrome workspace", null, "open chrome") }
        };

        var match = _matcher.MatchSpeech("please open chrome now", settings);

        Assert.NotNull(match);
        Assert.Equal(CommandTargetKind.Environment, match!.TargetKind);
        Assert.Equal("env-chrome", match.TargetId);
        Assert.Equal("open chrome", match.MatchedPhrase);
    }

    [Fact]
    public void MatchSpeech_PrefersLongestEmbeddedPhrase_RegardlessOfDeclarationOrder()
    {
        var settings = new AppSettings
        {
            QuickTargets = new List<QuickTarget> { Quick("q-open-chrome", "Long first", "open chrome") },
            Environments = new List<EnvironmentProfile> { Env("env-open", "Short second", null, "open") }
        };

        var match = _matcher.MatchSpeech("please open chrome now", settings);

        Assert.NotNull(match);
        Assert.Equal("q-open-chrome", match!.TargetId);
        Assert.Equal("open chrome", match.MatchedPhrase);
    }

    [Fact]
    public void MatchSpeech_PrefersLongestExactPhrase_OverShorterExactPhrase()
    {
        var settings = new AppSettings
        {
            QuickTargets = new List<QuickTarget>
            {
                Quick("q-short", "Short", "chrome"),
                Quick("q-long", "Long", "chrome browser")
            }
        };

        var match = _matcher.MatchSpeech("chrome browser", settings);

        Assert.NotNull(match);
        Assert.Equal("q-long", match!.TargetId);
        Assert.Equal("chrome browser", match.MatchedPhrase);
    }

    [Fact]
    public void MatchSpeech_ExactPhraseOnOneTarget_BeatsEmbeddedPhraseOnAnotherTarget()
    {
        var settings = new AppSettings
        {
            QuickTargets = new List<QuickTarget> { Quick("q-exact", "Exact", "open chrome now") },
            Environments = new List<EnvironmentProfile> { Env("env-embed", "Embedded", null, "open chrome") }
        };

        var match = _matcher.MatchSpeech("open chrome now", settings);

        Assert.NotNull(match);
        Assert.Equal(CommandTargetKind.QuickTarget, match!.TargetKind);
        Assert.Equal("q-exact", match.TargetId);
        Assert.Equal("open chrome now", match.MatchedPhrase);
    }

    [Fact]
    public void MatchSpeech_LongerExactPhrase_ResolvesEarlierEqualLengthAmbiguity()
    {
        // "open" and "five" tie while scanning; the longer exact match from a third target must win.
        var settings = new AppSettings
        {
            QuickTargets = new List<QuickTarget>
            {
                Quick("q-a", "A", "open"),
                Quick("q-b", "B", "five")
            },
            Environments = new List<EnvironmentProfile> { Env("env-c", "C", null, "open five today") }
        };

        var match = _matcher.MatchSpeech("open five today", settings);

        Assert.NotNull(match);
        Assert.Equal(CommandTargetKind.Environment, match!.TargetKind);
        Assert.Equal("env-c", match.TargetId);
        Assert.Equal("open five today", match.MatchedPhrase);
    }

    // ---------------------------------------------------------------- Ambiguity and no-match

    [Fact]
    public void MatchSpeech_SameExactPhraseOnTwoTargets_IsAmbiguous_ReturnsNull()
    {
        var settings = new AppSettings
        {
            QuickTargets = new List<QuickTarget> { Quick("q1", "Chrome", "open chrome") },
            Environments = new List<EnvironmentProfile> { Env("e1", "Chrome env", null, "Open Chrome!") }
        };

        Assert.Null(_matcher.MatchSpeech("open chrome", settings));
    }

    [Fact]
    public void MatchSpeech_EqualLengthEmbeddedPhrasesOnTwoTargets_IsAmbiguous_ReturnsNull()
    {
        var settings = new AppSettings
        {
            QuickTargets = new List<QuickTarget> { Quick("q-alpha", "Alpha", "alpha") },
            Environments = new List<EnvironmentProfile> { Env("env-gamma", "Gamma", null, "gamma") }
        };

        Assert.Null(_matcher.MatchSpeech("alpha gamma", settings));
    }

    [Theory]
    [InlineData("hello world")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("...!!!")]
    [InlineData("open")]
    [InlineData("chrome open")]
    public void MatchSpeech_UnknownOrEmptyTranscript_ReturnsNull(string transcript)
    {
        Assert.Null(_matcher.MatchSpeech(transcript, OneQuick("open chrome")));
    }

    [Fact]
    public void MatchSpeech_NullTranscript_ReturnsNullWithoutThrowing()
    {
        Assert.Null(_matcher.MatchSpeech(null!, OneQuick("open chrome")));
    }

    [Fact]
    public void MatchSpeech_EmptySettings_ReturnsNull()
    {
        Assert.Null(_matcher.MatchSpeech("open chrome", new AppSettings()));
    }

    [Fact]
    public void MatchSpeech_IgnoresPhrasesThatNormalizeToEmpty()
    {
        Assert.Null(_matcher.MatchSpeech("anything", OneQuick("!!!")));
    }

    [Fact]
    public void MatchSpeech_NormalizesPhrasesAtMatchTime()
    {
        var settings = OneQuick("  Open   Chrome  ");

        var match = _matcher.MatchSpeech("open chrome", settings);

        Assert.NotNull(match);
        Assert.Equal("  Open   Chrome  ", match!.MatchedPhrase);
    }

    // ---------------------------------------------------------------- Target kinds

    [Fact]
    public void MatchSpeech_DistinguishesQuickTargetAndEnvironmentKinds()
    {
        var settings = new AppSettings
        {
            QuickTargets = new List<QuickTarget> { Quick("shared", "Quick", "quick phrase") },
            Environments = new List<EnvironmentProfile> { Env("shared", "Env", null, "env phrase") }
        };

        var quickMatch = _matcher.MatchSpeech("quick phrase", settings);
        var envMatch = _matcher.MatchSpeech("env phrase", settings);

        Assert.NotNull(quickMatch);
        Assert.Equal(CommandTargetKind.QuickTarget, quickMatch!.TargetKind);
        Assert.Equal("shared", quickMatch.TargetId);
        Assert.Equal("Quick", quickMatch.DisplayName);

        Assert.NotNull(envMatch);
        Assert.Equal(CommandTargetKind.Environment, envMatch!.TargetKind);
        Assert.Equal("shared", envMatch.TargetId);
        Assert.Equal("Env", envMatch.DisplayName);
    }

    // ---------------------------------------------------------------- Claps

    [Fact]
    public void MatchClapCount_UniqueCount_ReturnsEnvironmentMatch()
    {
        var settings = new AppSettings
        {
            QuickTargets = new List<QuickTarget> { Quick("q-chrome", "Chrome", "open chrome") },
            Environments = new List<EnvironmentProfile>
            {
                Env("env-work", "Work", 2, "start work"),
                Env("env-dev", "Dev", 3)
            }
        };

        var match = _matcher.MatchClapCount(2, settings);

        Assert.NotNull(match);
        Assert.Equal(TriggerKind.Claps, match!.Kind);
        Assert.Equal(CommandTargetKind.Environment, match.TargetKind);
        Assert.Equal("env-work", match.TargetId);
        Assert.Equal("Work", match.DisplayName);
        Assert.Equal("2 claps", match.MatchedPhrase);
        Assert.Equal(2, match.ClapCount);
        Assert.Null(match.Transcript);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(21)]
    [InlineData(int.MaxValue)]
    public void MatchClapCount_UnknownOrNonPositiveCount_ReturnsNull(int count)
    {
        var settings = new AppSettings { Environments = new List<EnvironmentProfile> { Env("env-work", "Work", 2, "start work") } };

        Assert.Null(_matcher.MatchClapCount(count, settings));
    }

    [Fact]
    public void MatchClapCount_QuickTargetOnly_ReturnsNull()
    {
        Assert.Null(_matcher.MatchClapCount(1, OneQuick("open chrome")));
    }

    [Fact]
    public void MatchClapCount_EmptySettings_ReturnsNull()
    {
        Assert.Null(_matcher.MatchClapCount(1, new AppSettings()));
    }

    [Fact]
    public void MatchClapCount_EveryConfiguredCountIsReachable()
    {
        var settings = new AppSettings
        {
            Environments = new List<EnvironmentProfile>
            {
                Env("env-a", "One", 1),
                Env("env-b", "Five", 5),
                Env("env-c", "Twenty", 20)
            }
        };

        Assert.Equal("env-a", _matcher.MatchClapCount(1, settings)!.TargetId);
        Assert.Equal("env-b", _matcher.MatchClapCount(5, settings)!.TargetId);
        Assert.Equal("env-c", _matcher.MatchClapCount(20, settings)!.TargetId);
        Assert.Null(_matcher.MatchClapCount(2, settings));
    }

    [Fact]
    public void MatchSpeech_OnEnvironmentThatAlsoHasClapCount_ReturnsVoiceMatchOnly()
    {
        var settings = new AppSettings { Environments = new List<EnvironmentProfile> { Env("env-work", "Work", 2, "start work") } };

        var match = _matcher.MatchSpeech("start work", settings);

        Assert.NotNull(match);
        Assert.Equal(TriggerKind.Voice, match!.Kind);
        Assert.Equal(CommandTargetKind.Environment, match.TargetKind);
        Assert.Equal("env-work", match.TargetId);
        Assert.Equal("start work", match.MatchedPhrase);
        Assert.Null(match.ClapCount);
    }
}
