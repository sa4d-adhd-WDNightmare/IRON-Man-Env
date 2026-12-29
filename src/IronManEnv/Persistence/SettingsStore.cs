using System.Globalization;
using System.Text;
using System.Text.Json;
using IronManEnv.Core;

namespace IronManEnv.Persistence;

/// <summary>
/// Outcome of a <see cref="SettingsStore.Load"/> call. Never represents a crash:
/// when the on-disk file cannot be used, <see cref="Settings"/> is a safe, empty default
/// and <see cref="Warning"/> explains what happened so the caller can surface it.
/// </summary>
public sealed class SettingsLoadResult
{
    /// <summary>The loaded settings, or a fresh safe default snapshot.</summary>
    public AppSettings Settings { get; init; } = new();

    /// <summary>True when a valid settings file was read. False for missing/unusable files.</summary>
    public bool LoadedFromFile { get; init; }

    /// <summary>True when the malformed file was moved to <see cref="BackupPath"/>.</summary>
    public bool RecoveredFromInvalidFile => BackupPath is not null;

    /// <summary>Human-readable warning when the file was unusable; null for a clean load or a missing file.</summary>
    public string? Warning { get; init; }

    /// <summary>Full path of the timestamped backup of a malformed settings file, if one was made.</summary>
    public string? BackupPath { get; init; }
}

/// <summary>
/// Local JSON persistence for <see cref="AppSettings"/>. The store is deliberately synchronous:
/// callers are small, files are tiny, and save is invoked from one place (the controller).
/// </summary>
public sealed class SettingsStore
{
    public const string SettingsFileName = "settings.json";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly object _sync = new();

    public SettingsStore(string dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
            throw new ArgumentException("A data directory is required.", nameof(dataDirectory));

        DataDirectory = Path.GetFullPath(dataDirectory);
        SettingsPath = Path.Combine(DataDirectory, SettingsFileName);
    }

    /// <summary>Absolute directory that contains <see cref="SettingsPath"/>.</summary>
    public string DataDirectory { get; }

    /// <summary>Absolute path of settings.json.</summary>
    public string SettingsPath { get; }

    /// <summary>The most recent load result (useful for surfacing warnings after the fact).</summary>
    public SettingsLoadResult? LastLoadResult { get; private set; }

    /// <summary>Warning from the most recent load, or null when nothing went wrong.</summary>
    public string? LastLoadWarning => LastLoadResult?.Warning;

    /// <summary>
    /// Loads settings. A missing file returns fresh defaults (no environments, no quick targets,
    /// no sample layout) with <see cref="SettingsLoadResult.LoadedFromFile"/> = false and no warning.
    /// Unparsable JSON is moved aside to <c>settings.invalid-&lt;timestamp&gt;.json</c> and fresh
    /// defaults are returned with a warning; this method does not throw for bad file contents.
    /// </summary>
    public SettingsLoadResult Load()
    {
        lock (_sync)
        {
            SettingsLoadResult result;

            if (!File.Exists(SettingsPath))
            {
                result = new SettingsLoadResult { Settings = CreateDefaults(), LoadedFromFile = false };
            }
            else
            {
                string? json = null;
                string? readError = null;
                try
                {
                    json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    readError = ex.Message;
                }

                result = json is not null
                    ? LoadFromJson(json)
                    : new SettingsLoadResult
                    {
                        Settings = CreateDefaults(),
                        LoadedFromFile = false,
                        Warning = $"The settings file could not be read ({readError}). Default settings are in use; " +
                                  "the file was left in place so it can be inspected or repaired."
                    };
            }

            LastLoadResult = result;
            return result;
        }
    }

    /// <summary>
    /// Serializes and atomically replaces <see cref="SettingsPath"/> via a temp file in the same
    /// directory. Creates the data directory when needed. Missing collection/IDs/strings are
    /// normalized in place before writing (so the caller's snapshot matches what was persisted).
    /// </summary>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_sync)
        {
            Normalize(settings);
            Directory.CreateDirectory(DataDirectory);

            var json = JsonSerializer.Serialize(settings, JsonDefaults.Options);
            var bytes = Utf8NoBom.GetBytes(json);
            var tempPath = Path.Combine(
                DataDirectory,
                $".{SettingsFileName}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");

            try
            {
                using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                           4096, FileOptions.WriteThrough))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true);
                }

                ReplaceWithTempFile(tempPath);
            }
            catch
            {
                TryDelete(tempPath);
                throw;
            }
        }
    }

    /// <summary>Fresh default settings. Always empty: no environment, layout, or quick target is preset.</summary>
    public static AppSettings CreateDefaults()
    {
        var settings = new AppSettings();
        Normalize(settings);
        return settings;
    }

    private SettingsLoadResult LoadFromJson(string json)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonDefaults.Options);
            if (settings is null)
            {
                return RecoverFromInvalidFile("the file did not contain a settings object");
            }

            Normalize(settings);
            return new SettingsLoadResult { Settings = settings, LoadedFromFile = true };
        }
        catch (JsonException ex)
        {
            return RecoverFromInvalidFile(ex.Message);
        }
        catch (NotSupportedException ex)
        {
            return RecoverFromInvalidFile(ex.Message);
        }
    }

    private SettingsLoadResult RecoverFromInvalidFile(string reason)
    {
        string? backupPath = null;
        string? moveError = null;

        try
        {
            backupPath = CreateBackupPath();
            File.Move(SettingsPath, backupPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            moveError = ex.Message;
            backupPath = null;
        }

        var detail = string.IsNullOrWhiteSpace(reason) ? "it could not be parsed" : reason.Trim();
        if (detail.Length > 240) detail = detail[..240] + "…";

        var warning = backupPath is not null
            ? $"The settings file was not valid ({detail}). It was moved to '{backupPath}' and safe default settings were loaded."
            : $"The settings file was not valid ({detail}) and could not be moved aside ({moveError}). " +
              "Safe default settings were loaded; saving settings will overwrite the invalid file.";

        return new SettingsLoadResult
        {
            Settings = CreateDefaults(),
            LoadedFromFile = false,
            Warning = warning,
            BackupPath = backupPath
        };
    }

    private string CreateBackupPath()
    {
        var stem = Path.GetFileNameWithoutExtension(SettingsFileName);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var candidate = Path.Combine(DataDirectory, $"{stem}.invalid-{stamp}.json");
        var suffix = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(DataDirectory, $"{stem}.invalid-{stamp}-{suffix}.json");
            suffix++;
        }
        return candidate;
    }

    private void ReplaceWithTempFile(string tempPath)
    {
        if (File.Exists(SettingsPath))
        {
            try
            {
                File.Replace(tempPath, SettingsPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                return;
            }
            catch (IOException)
            {
                // Some file systems / transient sharing violations do not support Replace.
                // Fall through to a same-volume rename (also atomic for readers on NTFS).
            }
            catch (PlatformNotSupportedException)
            {
                // Fall through to move.
            }
        }

        File.Move(tempPath, SettingsPath, overwrite: true);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* cleanup only */ }
    }

    /// <summary>
    /// Fills null collections/strings and generates missing IDs. Values that are present are
    /// preserved exactly (including out-of-range numbers, which the central validator reports).
    /// </summary>
    internal static void Normalize(AppSettings settings)
    {
        settings.Trigger ??= new TriggerSettings();
        settings.QuickTargets ??= new List<QuickTarget>();
        settings.Environments ??= new List<EnvironmentProfile>();

        // Rebuild labels with a case-insensitive comparer (JSON deserialization loses it).
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (settings.DisplayLabels is not null)
        {
            foreach (var pair in settings.DisplayLabels)
            {
                if (pair.Key is null) continue;
                labels[pair.Key] = pair.Value ?? "";
            }
        }
        settings.DisplayLabels = labels;

        var trigger = settings.Trigger;
        trigger.Hotkey ??= "Ctrl+Alt+Space";
        trigger.WhisperLanguage ??= "auto";
        trigger.WhisperModelPath ??= "";

        var quickTargets = new List<QuickTarget>(settings.QuickTargets.Count);
        foreach (var quick in settings.QuickTargets)
        {
            if (quick is null) continue;
            EnsureId(quick.Id, id => quick.Id = id);
            quick.Name ??= "";
            quick.TargetPath ??= "";
            quick.Arguments ??= "";
            quick.WorkingDirectory ??= "";
            quick.VoicePhrases = CleanPhrases(quick.VoicePhrases);
            quickTargets.Add(quick);
        }
        settings.QuickTargets = quickTargets;

        var environments = new List<EnvironmentProfile>(settings.Environments.Count);
        foreach (var env in settings.Environments)
        {
            if (env is null) continue;
            EnsureId(env.Id, id => env.Id = id);
            env.Name ??= "";
            env.Notes ??= "";
            env.VoicePhrases = CleanPhrases(env.VoicePhrases);

            var actions = new List<EnvironmentAction>();
            if (env.Actions is not null)
            {
                foreach (var action in env.Actions)
                {
                    if (action is null) continue;
                    EnsureId(action.Id, id => action.Id = id);
                    action.Name ??= "";
                    action.Target ??= "";
                    action.Arguments ??= "";
                    action.WorkingDirectory ??= "";
                    action.Notes ??= "";
                    if (action.Placement is { } placement)
                    {
                        placement.DisplayId ??= "";
                    }
                    actions.Add(action);
                }
            }
            env.Actions = actions;
            environments.Add(env);
        }
        settings.Environments = environments;
    }

    private static List<string> CleanPhrases(List<string>? phrases)
    {
        var result = new List<string>();
        if (phrases is null) return result;
        foreach (var phrase in phrases)
        {
            if (phrase is null) continue;
            result.Add(phrase);
        }
        return result;
    }

    private static void EnsureId(string? value, Action<string> assign)
    {
        if (string.IsNullOrWhiteSpace(value)) assign(Guid.NewGuid().ToString("N"));
    }
}
