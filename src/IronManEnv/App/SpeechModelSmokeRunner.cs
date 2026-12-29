using System.Diagnostics;
using System.Text.Json;
using IronManEnv.Audio;
using IronManEnv.Core;

namespace IronManEnv.Runtime;

/// <summary>
/// Developer-only verification of the local Whisper model. It may download the default model
/// into an explicit model directory and transcribes an explicit WAV file. It never touches
/// the microphone, user settings, or the global shortcut.
/// </summary>
internal static class SpeechModelSmokeRunner
{
    public static int Run(string[] args)
    {
        var modelDir = ReadOption(args, "--model-dir");
        var wavPath = ReadOption(args, "--wav");
        var reportPath = ReadOption(args, "--report");
        var language = ReadOption(args, "--language") ?? "auto";
        var ok = false;
        string? error = null;
        string? transcript = null;
        string? modelPath = null;
        bool downloaded = false;
        var downloadMs = 0L;
        var transcribeMs = 0L;
        try
        {
            if (string.IsNullOrWhiteSpace(modelDir)) throw new ArgumentException("--model-dir is required");
            if (string.IsNullOrWhiteSpace(wavPath)) throw new ArgumentException("--wav is required");
            var manager = new WhisperModelManager(Path.GetFullPath(modelDir));
            modelPath = manager.DefaultModelPath;
            var alreadyReady = manager.IsModelReady();
            var sw = Stopwatch.StartNew();
            if (!alreadyReady || !args.Contains("--no-download", StringComparer.OrdinalIgnoreCase))
            {
                if (!alreadyReady)
                {
                    downloaded = true;
                    manager.EnsureModelAsync().GetAwaiter().GetResult();
                }
            }
            downloadMs = sw.ElapsedMilliseconds;
            var recognizer = new WhisperSpeechRecognizer(modelPath);
            if (!recognizer.IsReady) throw new InvalidOperationException("The local Whisper model is not ready after preparation.");
            var wav = File.ReadAllBytes(Path.GetFullPath(wavPath));
            sw.Restart();
            transcript = recognizer.TranscribeWavAsync(wav, language).GetAwaiter().GetResult();
            transcribeMs = sw.ElapsedMilliseconds;
            recognizer.DisposeAsync().AsTask().GetAwaiter().GetResult();
            ok = !string.IsNullOrWhiteSpace(transcript);
        }
        catch (Exception ex)
        {
            error = ex.ToString();
        }

        var report = new
        {
            ok,
            timestamp = DateTimeOffset.Now,
            modelPath,
            downloadedThisRun = downloaded,
            downloadMs,
            transcribeMs,
            language,
            wavPath,
            transcript,
            error
        };
        if (!string.IsNullOrWhiteSpace(reportPath))
        {
            try
            {
                var full = Path.GetFullPath(reportPath);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, JsonSerializer.Serialize(report, JsonDefaults.Options));
            }
            catch { /* exit code is authoritative */ }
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
