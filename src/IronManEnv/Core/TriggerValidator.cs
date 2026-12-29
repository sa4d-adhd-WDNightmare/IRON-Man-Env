namespace IronManEnv.Core;

/// <summary>Checks that triggers are unambiguous and that layouts are internally valid.</summary>
public static class TriggerValidator
{
    public const int MinClapCount = 1;
    public const int MaxClapCount = 20;

    public static IReadOnlyList<string> Validate(AppSettings settings)
    {
        var errors = new List<string>();
        if (settings is null) { errors.Add("Settings are missing."); return errors; }
        if (settings.Environments is null) { errors.Add("Environments collection is missing."); return errors; }
        if (settings.QuickTargets is null) { errors.Add("Quick targets collection is missing."); return errors; }

        var t = settings.Trigger ??= new TriggerSettings();
        if (string.IsNullOrWhiteSpace(t.Hotkey)) errors.Add("Global shortcut cannot be empty.");
        if (t.ArmedTimeoutMs is < 2000 or > 60_000) errors.Add("Listening timeout must be between 2 and 60 seconds.");
        if (t.ClapFinalizeDelayMs is < 250 or > 3000) errors.Add("Clap finish delay must be between 250 and 3000 ms.");
        if (t.ClapMinIntervalMs is < 80 or > 600) errors.Add("Minimum gap between claps must be between 80 and 600 ms.");
        if (!double.IsFinite(t.ClapSensitivity) || t.ClapSensitivity is < 0.05 or > 1.0) errors.Add("Clap sensitivity must be between 0.05 and 1.0.");
        if (t.SpeechEndSilenceMs is < 250 or > 3000) errors.Add("Speech end silence must be between 250 and 3000 ms.");
        if (t.SpeechMinDurationMs is < 50 or > 1500) errors.Add("Minimum speech duration must be between 50 and 1500 ms.");
        if (string.IsNullOrWhiteSpace(t.WhisperLanguage)) errors.Add("Speech language cannot be empty; use 'auto' for automatic detection.");

        var phrases = new Dictionary<string, string>(StringComparer.Ordinal);
        var clapCounts = new Dictionary<int, string>();
        var envNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.Ordinal);

        void AddPhrase(string raw, string owner)
        {
            var normalized = PhraseNormalizer.Normalize(raw);
            if (normalized.Length == 0) { errors.Add($"{owner}: a voice phrase is empty after normalization."); return; }
            if (phrases.TryGetValue(normalized, out var existing))
            {
                if (!string.Equals(existing, owner, StringComparison.OrdinalIgnoreCase))
                    errors.Add($"Voice phrase '{raw}' is assigned to both '{existing}' and '{owner}'.");
                else
                    errors.Add($"{owner}: voice phrase '{raw}' is listed more than once.");
            }
            else phrases[normalized] = owner;
        }

        foreach (var quick in settings.QuickTargets)
        {
            if (quick is null) { errors.Add("Quick targets contain an empty entry."); continue; }
            var label = string.IsNullOrWhiteSpace(quick.Name) ? "(unnamed quick target)" : quick.Name.Trim();
            if (string.IsNullOrWhiteSpace(quick.Name)) errors.Add("A quick target needs a name.");
            if (!ids.Add("q:" + quick.Id)) errors.Add($"{label}: duplicate ID.");
            if (string.IsNullOrWhiteSpace(quick.TargetPath)) errors.Add($"{label}: program path cannot be empty.");
            if (quick.VoicePhrases is null) { errors.Add($"{label}: voice phrase list is missing."); }
            else
            {
                if (quick.VoicePhrases.Count == 0) errors.Add($"{label}: add at least one voice phrase.");
                foreach (var p in quick.VoicePhrases) AddPhrase(p, label);
            }
        }

        foreach (var env in settings.Environments)
        {
            if (env is null) { errors.Add("Environments contain an empty entry."); continue; }
            var label = string.IsNullOrWhiteSpace(env.Name) ? "(unnamed environment)" : env.Name.Trim();
            if (string.IsNullOrWhiteSpace(env.Name)) errors.Add("An environment needs a name.");
            else if (!envNames.Add(label)) errors.Add($"Environment name '{label}' is used more than once.");
            if (!ids.Add("e:" + env.Id)) errors.Add($"{label}: duplicate ID.");
            if (env.VoicePhrases is null) errors.Add($"{label}: voice phrase list is missing.");
            else if (env.VoicePhrases.Count == 0 && env.ClapCount is null) errors.Add($"{label}: add a voice phrase, a clap count, or both.");
            if (env.VoicePhrases is not null)
                foreach (var p in env.VoicePhrases) AddPhrase(p, label);
            if (env.ClapCount is int count)
            {
                if (count is < MinClapCount or > MaxClapCount) errors.Add($"{label}: clap count must be between {MinClapCount} and {MaxClapCount}.");
                else if (clapCounts.TryGetValue(count, out var other)) errors.Add($"Clap count {count} is assigned to both '{other}' and '{label}'.");
                else clapCounts[count] = label;
            }
            if (!Enum.IsDefined(env.MissingDisplayBehavior)) errors.Add($"{label}: unknown missing-display behavior.");

            var actionIds = new HashSet<string>();
            if (env.Actions is null) { errors.Add($"{label}: actions collection is missing."); continue; }
            foreach (var action in env.Actions)
            {
                if (action is null) { errors.Add($"{label}: actions contain an empty entry."); continue; }
                var actionLabel = string.IsNullOrWhiteSpace(action.Name) ? $"{label} / (unnamed action)" : $"{label} / {action.Name.Trim()}";
                if (!actionIds.Add(action.Id)) errors.Add($"{actionLabel}: duplicate action ID inside the environment.");
                if (string.IsNullOrWhiteSpace(action.Name)) errors.Add($"{label}: every action needs a name.");
                if (!Enum.IsDefined(action.Kind)) { errors.Add($"{actionLabel}: unknown action type."); continue; }
                if (action.Placement is { } p)
                {
                    if (!action.Kind.SupportsWindowPlacement()) errors.Add($"{actionLabel}: window placement is only valid for Application actions.");
                    if (string.IsNullOrWhiteSpace(p.DisplayId)) errors.Add($"{actionLabel}: choose a display for the window.");
                    if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(p.Width) || !double.IsFinite(p.Height) ||
                        p.X is < -0.0001 or > 1.0001 || p.Y is < -0.0001 or > 1.0001 ||
                        p.Width is <= 0 or > 1.0001 || p.Height is <= 0 or > 1.0001 ||
                        p.X + p.Width > 1.0001 || p.Y + p.Height > 1.0001)
                        errors.Add($"{actionLabel}: window placement must stay inside its display (use fractions from 0 to 1).");
                    if (!Enum.IsDefined(p.State)) errors.Add($"{actionLabel}: unknown window state.");
                }
                if (action.Kind == ActionKind.Comment) continue;
                if (string.IsNullOrWhiteSpace(action.Target)) errors.Add($"{actionLabel}: target cannot be empty.");
                if (action.Kind == ActionKind.Url && !string.IsNullOrWhiteSpace(action.Target) &&
                    (!Uri.TryCreate(action.Target, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
                    errors.Add($"{actionLabel}: URL must start with http:// or https://.");
                if (!Enum.IsDefined(action.IfRunning)) errors.Add($"{actionLabel}: unknown already-running behavior.");
            }
        }
        return errors;
    }
}
