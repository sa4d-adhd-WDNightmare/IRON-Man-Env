using System.Globalization;
using System.Text;

namespace IronManEnv.Core;

public static class PhraseNormalizer
{
    private static bool IsIgnored(char c) =>
        char.IsPunctuation(c) || char.IsSymbol(c) || char.IsControl(c) ||
        c is '\u0640' or '\u064B' or '\u064C' or '\u064D' or '\u064E' or '\u064F' or '\u0650' or '\u0651' or '\u0652' or '\u0653' or '\u0654' or '\u0655' or '\u0670';

    /// <summary>Case-folds, removes punctuation/diacritics, and collapses whitespace.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var normalized = text.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var sb = new StringBuilder(normalized.Length);
        var pendingSpace = false;
        foreach (var raw in normalized)
        {
            var c = raw;
            if (c == '\u0623' || c == '\u0625' || c == '\u0622' || c == '\u0671') c = '\u0627';
            else if (c == '\u0649') c = '\u064A';
            else if (c == '\u0629') c = '\u0647';
            if (char.IsWhiteSpace(c)) { pendingSpace = sb.Length > 0; continue; }
            if (IsIgnored(c)) continue;
            if (pendingSpace && sb.Length > 0) sb.Append(' ');
            pendingSpace = false;
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }
}

public sealed class CommandMatcher : ICommandMatcher
{
    private sealed record Candidate(CommandTargetKind Kind, string TargetId, string DisplayName, string Phrase, string Normalized);

    public TriggerMatch? MatchSpeech(string transcript, AppSettings settings)
    {
        var heard = PhraseNormalizer.Normalize(transcript);
        if (heard.Length == 0) return null;

        var candidates = BuildCandidates(settings);
        Candidate? best = null;
        var bestScore = -1;
        (CommandTargetKind, string?)? bestTarget = null;
        var ambiguous = false;

        foreach (var candidate in candidates)
        {
            if (candidate.Normalized.Length == 0) continue;
            int score;
            if (heard == candidate.Normalized)
                score = 100_000 + candidate.Normalized.Length;
            else if (($" {heard} ").Contains($" {candidate.Normalized} ", StringComparison.Ordinal))
                score = 10_000 + candidate.Normalized.Length;
            else
                continue;

            var targetKey = (candidate.Kind, candidate.TargetId);
            if (score > bestScore)
            {
                best = candidate;
                bestScore = score;
                bestTarget = targetKey;
                ambiguous = false;
            }
            else if (score == bestScore && targetKey != bestTarget)
            {
                ambiguous = true;
            }
        }

        if (best is null || ambiguous) return null;
        return new TriggerMatch(TriggerKind.Voice, best.Kind, best.TargetId, best.DisplayName, best.Phrase, transcript);
    }

    public TriggerMatch? MatchClapCount(int count, AppSettings settings)
    {
        if (count <= 0) return null;
        var matches = settings.Environments.Where(e => e is not null && e.ClapCount == count).Take(2).ToList();
        if (matches.Count != 1) return null;
        var env = matches[0];
        return new TriggerMatch(TriggerKind.Claps, CommandTargetKind.Environment, env.Id, env.Name, $"{count} claps", ClapCount: count);
    }

    private static List<Candidate> BuildCandidates(AppSettings settings)
    {
        var result = new List<Candidate>();
        foreach (var target in settings.QuickTargets)
            foreach (var phrase in target.VoicePhrases)
                result.Add(new Candidate(CommandTargetKind.QuickTarget, target.Id, target.Name, phrase, PhraseNormalizer.Normalize(phrase)));
        foreach (var env in settings.Environments)
            foreach (var phrase in env.VoicePhrases)
                result.Add(new Candidate(CommandTargetKind.Environment, env.Id, env.Name, phrase, PhraseNormalizer.Normalize(phrase)));
        return result;
    }
}
