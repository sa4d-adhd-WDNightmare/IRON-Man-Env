using System.Text.Json;
using System.Text.Json.Serialization;

namespace IronManEnv.Core;

/// <summary>User-editable settings persisted as local JSON.</summary>
public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    public TriggerSettings Trigger { get; set; } = new();
    public List<QuickTarget> QuickTargets { get; set; } = new();
    public List<EnvironmentProfile> Environments { get; set; } = new();
    public Dictionary<string, string> DisplayLabels { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public AppSettings DeepClone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, JsonDefaults.Options), JsonDefaults.Options)!;
}

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}

public sealed class TriggerSettings
{
    public string Hotkey { get; set; } = "Ctrl+Alt+Space";
    public int ArmedTimeoutMs { get; set; } = 8000;
    public int ClapFinalizeDelayMs { get; set; } = 650;
    public int ClapMinIntervalMs { get; set; } = 170;
    public double ClapSensitivity { get; set; } = 0.6;
    public int SpeechEndSilenceMs { get; set; } = 800;
    public int SpeechMinDurationMs { get; set; } = 180;
    public string WhisperLanguage { get; set; } = "auto";
    public string WhisperModelPath { get; set; } = "";
}

/// <summary>A voice phrase that opens one program directly, without a workspace.</summary>
public sealed class QuickTarget
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public List<string> VoicePhrases { get; set; } = new();
    public string TargetPath { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
}

public sealed class EnvironmentProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public List<string> VoicePhrases { get; set; } = new();
    public int? ClapCount { get; set; }
    public MissingDisplayBehavior MissingDisplayBehavior { get; set; } = MissingDisplayBehavior.CancelIfMissing;
    public List<EnvironmentAction> Actions { get; set; } = new();
    public string Notes { get; set; } = "";

    public EnvironmentProfile DeepClone() =>
        JsonSerializer.Deserialize<EnvironmentProfile>(JsonSerializer.Serialize(this, JsonDefaults.Options), JsonDefaults.Options)!;
}

public enum MissingDisplayBehavior
{
    CancelIfMissing = 0,
    LaunchAvailable = 1
}

public enum ExistingWindowBehavior
{
    LaunchNew = 0,
    ReuseExisting = 1
}

public enum ActionKind
{
    Application = 0,
    File = 1,
    Folder = 2,
    Url = 3,
    PowerShellScript = 4,
    BatchScript = 5,
    Command = 6,
    Comment = 7
}

public static class ActionKindExtensions
{
    public static bool SupportsWindowPlacement(this ActionKind kind) => kind == ActionKind.Application;
    public static bool SupportsIfRunning(this ActionKind kind) => kind == ActionKind.Application;
    public static bool SupportsWorkingDirectory(this ActionKind kind) =>
        kind is ActionKind.Application or ActionKind.PowerShellScript or ActionKind.BatchScript or ActionKind.Command;
    public static bool SupportsArguments(this ActionKind kind) =>
        kind is ActionKind.Application or ActionKind.PowerShellScript or ActionKind.BatchScript;
    public static bool SupportsHidden(this ActionKind kind) =>
        kind is ActionKind.PowerShellScript or ActionKind.BatchScript or ActionKind.Command;
}

public sealed class EnvironmentAction
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public ActionKind Kind { get; set; } = ActionKind.Application;
    public string Target { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public ExistingWindowBehavior IfRunning { get; set; } = ExistingWindowBehavior.LaunchNew;
    public WindowPlacement? Placement { get; set; }
    public bool RunHidden { get; set; }
    public bool ConfirmBeforeRun { get; set; }
    public string Notes { get; set; } = "";
}

public enum PlacementState
{
    Normal = 0,
    Maximized = 1,
    Minimized = 2
}

/// <summary>Position and size as fractions (0..1) of a display's usable work area.</summary>
public sealed class WindowPlacement
{
    public string DisplayId { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 0.5;
    public double Height { get; set; } = 1.0;
    public PlacementState State { get; set; } = PlacementState.Normal;
}

/// <summary>A live display's usable (work) area in physical pixels.</summary>
public sealed record DisplayInfo
{
    public string Id { get; init; } = "";
    public string DeviceName { get; init; } = "";
    public string Label { get; init; } = "";
    public string MonitorName { get; init; } = "";
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public bool IsPrimary { get; init; }
    public bool IsPortrait { get; init; }
    public int RotationDegrees { get; init; }
    public override string ToString() => Label;
}

public enum TriggerKind
{
    Voice = 0,
    Claps = 1
}

public enum CommandTargetKind
{
    QuickTarget = 0,
    Environment = 1
}

public sealed record TriggerMatch(
    TriggerKind Kind,
    CommandTargetKind TargetKind,
    string TargetId,
    string DisplayName,
    string MatchedPhrase,
    string? Transcript = null,
    int? ClapCount = null);

public enum ListenerState
{
    Idle = 0,
    Listening = 1,
    Recognizing = 2
}

public sealed record TriggerStateChangedEventArgs(ListenerState State, string Message);
public sealed record TriggerDetectedEventArgs(TriggerMatch Match);
public sealed record AppNotificationEventArgs(string Message, bool IsError = false);
public sealed record SaveSettingsResult(bool Success, string Message, IReadOnlyList<string> Errors)
{
    public IReadOnlyList<string> ErrorList => Errors ?? Array.Empty<string>();
}
public sealed record WorkspaceRunResult(bool Success, string Summary, IReadOnlyList<string>? Errors = null)
{
    public IReadOnlyList<string> ErrorList => Errors ?? Array.Empty<string>();
    public static WorkspaceRunResult Ok(string summary) => new(true, summary);
    public static WorkspaceRunResult Fail(string summary, params string[] errors) => new(false, summary, errors);
}
