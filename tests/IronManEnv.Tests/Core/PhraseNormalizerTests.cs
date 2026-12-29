using IronManEnv.Core;
using Xunit;

namespace IronManEnv.Tests.Core;

public class PhraseNormalizerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    [InlineData("!!! --- ... ???")]
    [InlineData("،؟!")]
    public void Normalize_EmptyOrOnlyIgnoredCharacters_ReturnsEmpty(string? input)
    {
        Assert.Equal("", PhraseNormalizer.Normalize(input));
    }

    [Theory]
    [InlineData("  Open   CHROME  ", "open chrome")]
    [InlineData("Open\tChrome\r\nNow", "open chrome now")]
    [InlineData("Open\u00A0Chrome", "open chrome")]
    [InlineData("Ｏｐｅｎ　Ｃｈｒｏｍｅ", "open chrome")]
    [InlineData("OPEN", "open")]
    [InlineData(" open ", "open")]
    public void Normalize_FoldsCaseAndCollapsesWhitespace(string input, string expected)
    {
        Assert.Equal(expected, PhraseNormalizer.Normalize(input));
    }

    [Theory]
    [InlineData("Open Chrome!", "open chrome")]
    [InlineData("...Open, Chrome...?", "open chrome")]
    [InlineData("Open (Chrome)", "open chrome")]
    [InlineData("Don't stop", "dont stop")]
    [InlineData("「open」 chrome", "open chrome")]
    [InlineData("افتح، كروم؟", "افتح كروم")]
    public void Normalize_RemovesPunctuationWithoutLeavingExtraSpaces(string input, string expected)
    {
        Assert.Equal(expected, PhraseNormalizer.Normalize(input));
    }

    [Theory]
    [InlineData("أحمد", "احمد")]
    [InlineData("إعدادات", "اعدادات")]
    [InlineData("آلة", "اله")]
    [InlineData("\u0671ختبار", "اختبار")]
    [InlineData("مصطفى", "مصطفي")]
    [InlineData("الورشة", "الورشه")]
    [InlineData("مـرحبـا", "مرحبا")]
    [InlineData("مُحَمَّدٌ", "محمد")]
    [InlineData("اِفْتَحْ كَرُوم", "افتح كروم")]
    [InlineData("افْتَحْ كُرُوم", "افتح كروم")]
    public void Normalize_ArabicFoldsAlefYaaTaaMarbutaTatweelAndDiacritics(string input, string expected)
    {
        Assert.Equal(expected, PhraseNormalizer.Normalize(input));
    }

    [Theory]
    [InlineData("أحمد", "احمد")]
    [InlineData("إعدادات", "اعدادات")]
    [InlineData("مصطفى", "مصطفي")]
    [InlineData("الورشة", "الورشه")]
    public void Normalize_DifferentArabicSpellingsOfTheSameWord_Converge(string variant, string plain)
    {
        Assert.Equal(PhraseNormalizer.Normalize(plain), PhraseNormalizer.Normalize(variant));
    }

    [Theory]
    [InlineData("  Open, CHROME!  ", "open chrome")]
    [InlineData("open ورشة", "open ورشه")]
    [InlineData("Open  الورشة؟", "open الورشه")]
    [InlineData("افتح Chrome الآن", "افتح chrome الان")]
    public void Normalize_KeepsLatinAndArabicScriptsTogether(string input, string expected)
    {
        Assert.Equal(expected, PhraseNormalizer.Normalize(input));
    }

    [Theory]
    [InlineData("  Open, CHROME!  ")]
    [InlineData("اِفْتَحْ كَرُوم")]
    [InlineData("「Open」 ورشة، الآن")]
    public void Normalize_IsIdempotent(string input)
    {
        var once = PhraseNormalizer.Normalize(input);
        Assert.NotEqual("", once);
        Assert.Equal(once, PhraseNormalizer.Normalize(once));
    }

    [Fact]
    public void Normalize_PreservesDigitsInsideWords()
    {
        Assert.Equal("open 2 chrome", PhraseNormalizer.Normalize("Open 2 Chrome!"));
    }
}
