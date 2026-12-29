using System.Collections.Concurrent;
using System.Text.Json;
using IronManEnv.Audio;
using IronManEnv.Core;

namespace IronManEnv.Runtime;

/// <summary>
/// Developer-only hardware check: opens the default input through the real TriggerService, waits
/// briefly to confirm the microphone stays available, then cancels. No recognizer is invoked with
/// usable data and no audio is saved. Run with --mic-smoke-test --report &lt;file&gt;.
/// </summary>
internal static class MicSmokeRunner
{
    private sealed class NullRecognizer : ISpeechRecognizer
    {
        public bool IsReady => true;
        public Task<string> TranscribeWavAsync(byte[] wavBytes, string language, CancellationToken ct = default) => Task.FromResult("");
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    public static int Run(string[] args)
    {
        var reportPath = ReadOption(args, "--report");
        var note = "";
        var ok = false;
        var states = new ConcurrentQueue<string>();
        var notifications = new ConcurrentQueue<string>();
        var sawListening = false;
        var returnedToIdle = false;
        var error = "";
        ISpeechRecognizer? recognizer = null;
        TriggerService? service = null;
        try
        {
            var settings = new AppSettings { Trigger = new TriggerSettings { ArmedTimeoutMs = 5000 } };
            settings.Environments.Add(new EnvironmentProfile
            {
                Id = "mic-check", Name = "Microphone availability check", ClapCount = 2, VoicePhrases = new() { "mic check" }
            });
            recognizer = new NullRecognizer();
            service = new TriggerService(settings, recognizer, new CommandMatcher());
            service.StateChanged += (_, e) => states.Enqueue($"{e.State}: {e.Message}");
            service.Notification += (_, e) => notifications.Enqueue($"{(e.IsError ? "error" : "info")}: {e.Message}");
            service.ArmAsync().GetAwaiter().GetResult();
            Thread.Sleep(300);
            sawListening = service.State != ListenerState.Idle;
            Thread.Sleep(1700);
            service.Cancel();
            Thread.Sleep(600);
            returnedToIdle = service.State == ListenerState.Idle;
            var errors = notifications.Where(n => n.StartsWith("error:", StringComparison.Ordinal)).ToList();
            error = errors.Count == 0 ? "" : string.Join(" | ", errors);
            ok = sawListening && returnedToIdle && errors.Count == 0;
            note = "Opened the real default input for about 2 seconds and cancelled; no audio was written.";
        }
        catch (Exception ex)
        {
            error = ex.ToString();
        }
        finally
        {
            try { service?.DisposeAsync().AsTask().GetAwaiter().GetResult(); } catch { }
            try { recognizer?.DisposeAsync().AsTask().GetAwaiter().GetResult(); } catch { }
        }

        var report = new { ok, timestamp = DateTimeOffset.Now, note, sawListening, returnedToIdle, error, states = states.ToArray(), notifications = notifications.ToArray() };
        if (!string.IsNullOrWhiteSpace(reportPath))
        {
            try
            {
                var full = Path.GetFullPath(reportPath);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, JsonSerializer.Serialize(report, JsonDefaults.Options));
            }
            catch { }
        }
        return ok ? 0 : 2;
    }

    private static string? ReadOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }
}
