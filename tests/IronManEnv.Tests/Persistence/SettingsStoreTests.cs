using System.Text.Json;
using IronManEnv.Core;
using IronManEnv.Persistence;
using Xunit;

namespace IronManEnv.Tests.Persistence;

public sealed class SettingsStoreTests
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Options;

    [Fact]
    public void Save_then_load_roundtrips_arabic_english_and_unicode_paths()
    {
        using var root = new TempRoot();
        var dataDirectory = root.Sub("بيانات-データ-用户");
        var store = new SettingsStore(dataDirectory);

        Assert.Equal(Path.GetFullPath(dataDirectory), store.DataDirectory);
        Assert.Equal(Path.Combine(store.DataDirectory, "settings.json"), store.SettingsPath);
        Assert.False(Directory.Exists(dataDirectory), "Constructing the store must not create the directory.");

        var original = BuildRichSettings();
        store.Save(original);

        Assert.True(Directory.Exists(dataDirectory));
        Assert.True(File.Exists(store.SettingsPath));

        var result = new SettingsStore(dataDirectory).Load();
        Assert.True(result.LoadedFromFile);
        Assert.Null(result.Warning);
        Assert.Null(result.BackupPath);
        Assert.False(result.RecoveredFromInvalidFile);

        var loaded = result.Settings;
        Assert.Equal(JsonSerializer.Serialize(original, JsonOptions), JsonSerializer.Serialize(loaded, JsonOptions));

        // Explicit checks for the parts that matter most to the editor and matcher.
        Assert.Equal("Ctrl+Shift+F9", loaded.Trigger.Hotkey);
        Assert.Equal(15_000, loaded.Trigger.ArmedTimeoutMs);
        Assert.Equal(0.72, loaded.Trigger.ClapSensitivity);
        Assert.Equal("ar", loaded.Trigger.WhisperLanguage);
        Assert.Equal(@"C:\نماذج\Models\ggml-base.bin", loaded.Trigger.WhisperModelPath);

        var env = Assert.Single(loaded.Environments);
        Assert.Equal("العمل — Work", env.Name);
        Assert.Equal(new[] { "start work", "ابدأ العمل" }, env.VoicePhrases);
        Assert.Equal(3, env.ClapCount);
        Assert.Equal(MissingDisplayBehavior.LaunchAvailable, env.MissingDisplayBehavior);
        Assert.Equal("ملاحظات: English notes", env.Notes);

        var browser = env.Actions[0];
        Assert.Equal("المتصفح Browser", browser.Name);
        Assert.Equal(ActionKind.Application, browser.Kind);
        Assert.Equal(@"C:\Program Files\Google\Chrome\Application\chrome.exe", browser.Target);
        Assert.Equal(ExistingWindowBehavior.ReuseExisting, browser.IfRunning);
        Assert.NotNull(browser.Placement);
        Assert.Equal("display-acer", browser.Placement!.DisplayId);
        Assert.Equal(0.1234, browser.Placement.X);
        Assert.Equal(0.2345, browser.Placement.Y);
        Assert.Equal(0.4, browser.Placement.Width);
        Assert.Equal(0.5, browser.Placement.Height);
        Assert.Equal(PlacementState.Maximized, browser.Placement.State);

        var script = env.Actions[1];
        Assert.Equal(ActionKind.PowerShellScript, script.Kind);
        Assert.Equal(@"C:\سكربتات\setup.ps1", script.Target);
        Assert.True(script.RunHidden);
        Assert.True(script.ConfirmBeforeRun);
        Assert.Null(script.Placement);

        var comment = env.Actions[2];
        Assert.Equal(ActionKind.Comment, comment.Kind);
        Assert.False(comment.Enabled);

        var quick = Assert.Single(loaded.QuickTargets);
        Assert.Equal("المفكرة Notepad", quick.Name);
        Assert.Equal(new[] { "open notepad", "افتح المفكرة" }, quick.VoicePhrases);
        Assert.Equal(@"C:\Program Files\Notepad++\notepad++.exe", quick.TargetPath);
        Assert.Equal(@"C:\مجلد العمل", quick.WorkingDirectory);

        // DisplayLabels must remain case-insensitive after JSON deserialization replaced the dictionary.
        Assert.Equal("Main monitor", loaded.DisplayLabels["acer"]);
        Assert.Equal("الشاشة الجانبية", loaded.DisplayLabels["PHILIPS"]);
    }

    [Fact]
    public void Missing_file_returns_fresh_empty_defaults_and_writes_nothing()
    {
        using var root = new TempRoot();
        var dataDirectory = root.Sub("never-created");
        var store = new SettingsStore(dataDirectory);

        var result = store.Load();

        Assert.NotNull(result.Settings);
        Assert.False(result.LoadedFromFile);
        Assert.False(result.RecoveredFromInvalidFile);
        Assert.Null(result.Warning);
        Assert.Null(result.BackupPath);
        Assert.Same(result, store.LastLoadResult);
        Assert.Null(store.LastLoadWarning);

        // No preset environment, layout, or quick target may ever be created by the store.
        Assert.NotNull(result.Settings.Environments);
        Assert.NotNull(result.Settings.QuickTargets);
        Assert.NotNull(result.Settings.Trigger);
        Assert.NotNull(result.Settings.DisplayLabels);
        Assert.Empty(result.Settings.Environments);
        Assert.Empty(result.Settings.QuickTargets);
        Assert.Equal("Ctrl+Alt+Space", result.Settings.Trigger.Hotkey);
        Assert.Equal("auto", result.Settings.Trigger.WhisperLanguage);
        Assert.Equal("", result.Settings.Trigger.WhisperModelPath);

        Assert.False(Directory.Exists(dataDirectory), "Load must not create the data directory.");
        Assert.False(File.Exists(store.SettingsPath));

        // Each load returns a fresh object graph.
        var second = store.Load();
        Assert.NotSame(result.Settings, second.Settings);
        Assert.NotSame(result.Settings.Environments, second.Settings.Environments);
        Assert.NotSame(result.Settings.Trigger, second.Settings.Trigger);

        // Saving untouched defaults must still contain zero environments/targets.
        store.Save(result.Settings);
        var reloaded = store.Load();
        Assert.True(reloaded.LoadedFromFile);
        Assert.Empty(reloaded.Settings.Environments);
        Assert.Empty(reloaded.Settings.QuickTargets);
    }

    [Fact]
    public void Malformed_json_is_moved_to_a_timestamped_backup_and_defaults_are_returned()
    {
        using var root = new TempRoot();
        var store = new SettingsStore(root.Sub("bad-json"));
        Directory.CreateDirectory(store.DataDirectory);
        const string badJson = "{ \"Environments\": [ { \"Name\": \"Broken\", ";
        File.WriteAllText(store.SettingsPath, badJson);

        var result = store.Load();

        Assert.False(result.LoadedFromFile);
        Assert.True(result.RecoveredFromInvalidFile);
        Assert.NotNull(result.BackupPath);
        Assert.True(File.Exists(result.BackupPath));
        Assert.False(File.Exists(store.SettingsPath), "The invalid file should have been moved aside.");
        Assert.Equal(badJson, File.ReadAllText(result.BackupPath!));

        var backupName = Path.GetFileName(result.BackupPath!);
        Assert.StartsWith("settings.invalid-", backupName);
        Assert.EndsWith(".json", backupName);
        Assert.InRange(backupName.Length, "settings.invalid-".Length + 8, 80);
        Assert.Equal(store.DataDirectory, Path.GetDirectoryName(result.BackupPath)!, ignoreCase: true);

        Assert.NotNull(result.Warning);
        Assert.Contains("invalid", result.Warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(result.BackupPath!, result.Warning);
        Assert.Same(result, store.LastLoadResult);
        Assert.Equal(result.Warning, store.LastLoadWarning);

        // Safe defaults, never a preset environment.
        Assert.Empty(result.Settings.Environments);
        Assert.Empty(result.Settings.QuickTargets);
        Assert.Equal("Ctrl+Alt+Space", result.Settings.Trigger.Hotkey);

        // Once the bad file has been moved aside, a second load is clean.
        var second = store.Load();
        Assert.False(second.LoadedFromFile);
        Assert.Null(second.Warning);
        Assert.Null(second.BackupPath);
        Assert.Empty(second.Settings.Environments);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n\t")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("not json at all")]
    [InlineData("{\"Trigger\":\"oops\"}")]
    [InlineData("{\"Environments\":[")]
    [InlineData("{\"Environments\":[{\"Name\":\"X\",\"Actions\":[{\"Name\":\"a\",\"Kind\":\"NotAKind\"}]}]}")]
    [InlineData("{\"QuickTargets\":[{\"Name\":\"T\",\"VoicePhrases\":\"not-an-array\"}]}")]
    public void Unusable_json_variants_are_backed_up_and_recovered(string content)
    {
        using var root = new TempRoot();
        var store = new SettingsStore(root.Sub("variant"));
        Directory.CreateDirectory(store.DataDirectory);
        File.WriteAllText(store.SettingsPath, content);

        var result = store.Load();

        Assert.False(result.LoadedFromFile);
        Assert.True(result.RecoveredFromInvalidFile);
        Assert.NotNull(result.BackupPath);
        Assert.True(File.Exists(result.BackupPath));
        Assert.Equal(content, File.ReadAllText(result.BackupPath!));
        Assert.False(File.Exists(store.SettingsPath));
        Assert.NotNull(result.Warning);
        Assert.Empty(result.Settings.Environments);
        Assert.Empty(result.Settings.QuickTargets);
        Assert.NotNull(result.Settings.Trigger);
    }

    [Fact]
    public void A_second_malformed_file_gets_its_own_backup_without_overwriting_the_first()
    {
        using var root = new TempRoot();
        var store = new SettingsStore(root.Sub("two-bad-files"));
        Directory.CreateDirectory(store.DataDirectory);

        File.WriteAllText(store.SettingsPath, "{ first bad");
        var first = store.Load();
        File.WriteAllText(store.SettingsPath, "{ second bad");
        var second = store.Load();

        Assert.True(File.Exists(first.BackupPath));
        Assert.True(File.Exists(second.BackupPath));
        Assert.NotEqual(first.BackupPath, second.BackupPath);
        Assert.Equal("{ first bad", File.ReadAllText(first.BackupPath!));
        Assert.Equal("{ second bad", File.ReadAllText(second.BackupPath!));
    }

    [Fact]
    public void Load_generates_missing_ids_for_environments_actions_and_quick_targets()
    {
        using var root = new TempRoot();
        var store = new SettingsStore(root.Sub("missing-ids"));
        Directory.CreateDirectory(store.DataDirectory);
        const string json = """
            {
              "Environments": [
                {
                  "Id": "",
                  "Name": "Work",
                  "VoicePhrases": [ "work" ],
                  "Actions": [ { "Id": "", "Name": "Open", "Kind": "Application", "Target": "notepad.exe" } ]
                },
                {
                  "Name": "Omitted id",
                  "VoicePhrases": [ "play" ],
                  "Actions": [ { "Name": "Omitted action id", "Kind": "Url", "Target": "https://example.com" } ]
                }
              ],
              "QuickTargets": [ { "Id": "", "Name": "Calc", "TargetPath": "calc.exe", "VoicePhrases": [ "calculator" ] } ]
            }
            """;
        File.WriteAllText(store.SettingsPath, json);

        var result = store.Load();

        Assert.True(result.LoadedFromFile);
        Assert.Null(result.Warning);
        Assert.Equal(2, result.Settings.Environments.Count);

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var env in result.Settings.Environments)
        {
            Assert.True(Guid.TryParseExact(env.Id, "N", out _), $"Environment id was not generated: '{env.Id}'");
            Assert.True(ids.Add("e:" + env.Id), "Generated environment ids should be unique.");
            foreach (var action in env.Actions)
            {
                Assert.True(Guid.TryParseExact(action.Id, "N", out _), $"Action id was not generated: '{action.Id}'");
                Assert.True(ids.Add("a:" + action.Id), "Generated action ids should be unique.");
            }
        }

        var quick = Assert.Single(result.Settings.QuickTargets);
        Assert.True(Guid.TryParseExact(quick.Id, "N", out _));

        // Saving the loaded snapshot and loading again must keep the generated ids stable.
        var before = JsonSerializer.Serialize(result.Settings, JsonOptions);
        store.Save(result.Settings);
        var again = store.Load();
        Assert.Equal(before, JsonSerializer.Serialize(again.Settings, JsonOptions));
    }

    [Fact]
    public void Save_generates_missing_ids_and_normalizes_null_collections_in_place()
    {
        using var root = new TempRoot();
        var store = new SettingsStore(root.Sub("normalize-on-save"));

        // Build the graph first, then deliberately break parts the way loose JSON could.
        var settings = new AppSettings();
        settings.QuickTargets.Add(new QuickTarget { Id = "", Name = "Q", TargetPath = "calc.exe", VoicePhrases = { "calc" } });
        settings.Environments.Add(new EnvironmentProfile
        {
            Id = "  ",
            Name = "E",
            VoicePhrases = { "env" },
            Actions =
            {
                new EnvironmentAction { Id = "", Name = "A", Kind = ActionKind.Application, Target = "notepad.exe" }
            }
        });
        settings.Environments[0].Actions[0].Placement = new WindowPlacement { DisplayId = null!, Width = 0.5, Height = 0.5 };
        settings.Trigger = null!;
        settings.DisplayLabels = null!;
        settings.QuickTargets[0].VoicePhrases = null!;

        store.Save(settings);

        // The caller's snapshot is normalized in place, matching what was persisted.
        Assert.NotNull(settings.Trigger);
        Assert.NotNull(settings.DisplayLabels);
        Assert.NotNull(settings.QuickTargets);
        Assert.NotNull(settings.Environments);
        Assert.True(Guid.TryParseExact(settings.QuickTargets[0].Id, "N", out _));
        Assert.True(Guid.TryParseExact(settings.Environments[0].Id, "N", out _));
        Assert.True(Guid.TryParseExact(settings.Environments[0].Actions[0].Id, "N", out _));
        Assert.Equal("", settings.Environments[0].Actions[0].Placement!.DisplayId);
        Assert.Equal("Ctrl+Alt+Space", settings.Trigger.Hotkey);
        Assert.NotNull(settings.QuickTargets[0].VoicePhrases);
        Assert.Empty(settings.QuickTargets[0].VoicePhrases);

        var loaded = store.Load();
        Assert.True(loaded.LoadedFromFile);
        Assert.Equal(JsonSerializer.Serialize(settings, JsonOptions), JsonSerializer.Serialize(loaded.Settings, JsonOptions));
    }

    [Fact]
    public void Save_on_a_wholly_null_snapshot_replaces_collections_with_empty_ones()
    {
        using var root = new TempRoot();
        var store = new SettingsStore(root.Sub("all-null"));
        var settings = new AppSettings
        {
            Trigger = null!,
            DisplayLabels = null!,
            QuickTargets = null!,
            Environments = null!
        };

        store.Save(settings);

        Assert.NotNull(settings.Trigger);
        Assert.NotNull(settings.DisplayLabels);
        Assert.NotNull(settings.QuickTargets);
        Assert.NotNull(settings.Environments);
        var loaded = store.Load();
        Assert.Empty(loaded.Settings.QuickTargets);
        Assert.Empty(loaded.Settings.Environments);
        Assert.NotNull(loaded.Settings.Trigger);
    }

    [Fact]
    public void Load_normalizes_null_collections_and_strings_from_json()
    {
        using var root = new TempRoot();
        var store = new SettingsStore(root.Sub("null-json"));
        Directory.CreateDirectory(store.DataDirectory);
        File.WriteAllText(store.SettingsPath, """
            {
              "Trigger": null,
              "QuickTargets": null,
              "Environments": [
                {
                  "Name": null,
                  "VoicePhrases": null,
                  "Notes": null,
                  "Actions": [
                    { "Name": null, "Kind": "Application", "Target": null, "Arguments": null, "WorkingDirectory": null, "Notes": null }
                  ]
                }
              ],
              "DisplayLabels": null
            }
            """);

        var result = store.Load();

        Assert.True(result.LoadedFromFile);
        Assert.Null(result.Warning);

        var settings = result.Settings;
        Assert.NotNull(settings.Trigger);
        Assert.Equal("Ctrl+Alt+Space", settings.Trigger.Hotkey);
        Assert.NotNull(settings.QuickTargets);
        Assert.Empty(settings.QuickTargets);
        Assert.NotNull(settings.DisplayLabels);
        Assert.Empty(settings.DisplayLabels);

        var env = Assert.Single(settings.Environments);
        Assert.False(string.IsNullOrWhiteSpace(env.Id));
        Assert.Equal("", env.Name);
        Assert.Equal("", env.Notes);
        Assert.NotNull(env.VoicePhrases);
        Assert.Empty(env.VoicePhrases);
        Assert.NotNull(env.Actions);

        var action = Assert.Single(env.Actions);
        Assert.False(string.IsNullOrWhiteSpace(action.Id));
        Assert.Equal("", action.Name);
        Assert.Equal("", action.Target);
        Assert.Equal("", action.Arguments);
        Assert.Equal("", action.WorkingDirectory);
        Assert.Equal("", action.Notes);
    }

    [Fact]
    public void Load_preserves_present_values_so_the_central_validator_can_report_them()
    {
        using var root = new TempRoot();
        var store = new SettingsStore(root.Sub("leave-invalid-values"));
        Directory.CreateDirectory(store.DataDirectory);
        File.WriteAllText(store.SettingsPath, """
            {
              "Trigger": { "Hotkey": "Ctrl+Alt+Space", "ArmedTimeoutMs": 1 },
              "Environments": [
                { "Id": "fixed-id", "Name": "Work", "VoicePhrases": [ "work" ], "ClapCount": 99, "Actions": [] }
              ],
              "QuickTargets": []
            }
            """);

        var result = store.Load();

        Assert.True(result.LoadedFromFile);
        var env = Assert.Single(result.Settings.Environments);
        Assert.Equal("fixed-id", env.Id);
        Assert.Equal(99, env.ClapCount);
        Assert.Equal(1, result.Settings.Trigger.ArmedTimeoutMs);

        var errors = TriggerValidator.Validate(result.Settings);
        Assert.NotEmpty(errors);
        Assert.Contains(errors, e => e.Contains("Listening timeout", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("clap count", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Save_replaces_the_previous_file_and_leaves_no_temp_files_behind()
    {
        using var root = new TempRoot();
        var store = new SettingsStore(root.Sub("overwrite"));

        var first = BuildRichSettings();
        first.Environments[0].Name = "First name";
        store.Save(first);
        var firstJson = File.ReadAllText(store.SettingsPath);

        var second = BuildRichSettings();
        second.Environments[0].Name = "Second name";
        store.Save(second);

        var files = Directory.GetFiles(store.DataDirectory);
        Assert.Equal(new[] { store.SettingsPath }, files);
        Assert.NotEqual(firstJson, File.ReadAllText(store.SettingsPath));

        var loaded = store.Load();
        Assert.True(loaded.LoadedFromFile);
        Assert.Equal("Second name", loaded.Settings.Environments[0].Name);
        Assert.Single(loaded.Settings.Environments);

        // The persisted file must be plain UTF-8 JSON without a BOM.
        var bytes = File.ReadAllBytes(store.SettingsPath);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        _ = JsonDocument.Parse(bytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_rejects_an_empty_data_directory(string dataDirectory)
    {
        Assert.Throws<ArgumentException>(() => new SettingsStore(dataDirectory));
    }

    private static AppSettings BuildRichSettings()
    {
        return new AppSettings
        {
            Trigger = new TriggerSettings
            {
                Hotkey = "Ctrl+Shift+F9",
                ArmedTimeoutMs = 15_000,
                ClapFinalizeDelayMs = 700,
                ClapMinIntervalMs = 180,
                ClapSensitivity = 0.72,
                SpeechEndSilenceMs = 900,
                SpeechMinDurationMs = 200,
                WhisperLanguage = "ar",
                WhisperModelPath = @"C:\نماذج\Models\ggml-base.bin"
            },
            QuickTargets =
            {
                new QuickTarget
                {
                    Id = "quick-1",
                    Name = "المفكرة Notepad",
                    VoicePhrases = { "open notepad", "افتح المفكرة" },
                    TargetPath = @"C:\Program Files\Notepad++\notepad++.exe",
                    Arguments = "--new",
                    WorkingDirectory = @"C:\مجلد العمل"
                }
            },
            Environments =
            {
                new EnvironmentProfile
                {
                    Id = "env-1",
                    Name = "العمل — Work",
                    VoicePhrases = { "start work", "ابدأ العمل" },
                    ClapCount = 3,
                    MissingDisplayBehavior = MissingDisplayBehavior.LaunchAvailable,
                    Notes = "ملاحظات: English notes",
                    Actions =
                    {
                        new EnvironmentAction
                        {
                            Id = "a-1",
                            Name = "المتصفح Browser",
                            Kind = ActionKind.Application,
                            Target = @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                            Arguments = "--profile-directory=Default",
                            WorkingDirectory = @"C:\مجلد العمل",
                            Enabled = true,
                            IfRunning = ExistingWindowBehavior.ReuseExisting,
                            Placement = new WindowPlacement
                            {
                                DisplayId = "display-acer",
                                X = 0.1234,
                                Y = 0.2345,
                                Width = 0.4,
                                Height = 0.5,
                                State = PlacementState.Maximized
                            },
                            Notes = "Main window — النافذة الرئيسية"
                        },
                        new EnvironmentAction
                        {
                            Id = "a-2",
                            Name = "Run script",
                            Kind = ActionKind.PowerShellScript,
                            Target = @"C:\سكربتات\setup.ps1",
                            Arguments = "-NoProfile",
                            WorkingDirectory = @"C:\سكربتات",
                            Enabled = true,
                            RunHidden = true,
                            ConfirmBeforeRun = true
                        },
                        new EnvironmentAction
                        {
                            Id = "a-3",
                            Name = "ملاحظة",
                            Kind = ActionKind.Comment,
                            Target = "",
                            Enabled = false,
                            Notes = "Only a note."
                        }
                    }
                }
            },
            DisplayLabels =
            {
                ["Acer"] = "Main monitor",
                ["Philips"] = "الشاشة الجانبية"
            }
        };
    }

    private sealed class TempRoot : IDisposable
    {
        private readonly string _path;

        public TempRoot()
        {
            _path = Path.Combine(Path.GetTempPath(), "IRON-Man-Env-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_path);
        }

        public string Sub(string name) => Path.Combine(_path, name);

        public void Dispose()
        {
            try { Directory.Delete(_path, recursive: true); }
            catch { /* best effort cleanup of test scratch data */ }
        }
    }
}
