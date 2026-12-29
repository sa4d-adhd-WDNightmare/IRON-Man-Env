# IRON-Man-Env — QA Report (Core tests, defect log, requirements audit)

Author: `qa-review` (QA subagent). Date: 2026-12-28 (PT).

Scope: QA-owned files only were written: `tests/IronManEnv.Tests/Core/**`, `scripts/**`, `docs/QA*`.
No production code was changed by QA. Everything else below is from read-only inspection of the
working tree while other agents were writing `Audio/**`, `Workspace/**`, `UI/**`, `Persistence/**`,
`Runtime/**` (formerly `App/**`).

---

## 1. How to run

The user profile is read-only for dotnet/NuGet/MSBuild and `pwsh` is not installed (Windows
PowerShell 5.1 is), so the scripts point every cache at `<repo>\.tools` and build into
`<repo>\.tools\qa-artifacts*` (git-ignored). No admin rights, GUI automation or microphone are used.

```powershell
# Core tests in the real test project (also compiles the other agents' code and tests)
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\test-core.ps1

# Core tests only, in a generated Core-only harness (used while the full project was mid-edit)
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\test-core-isolated.ps1

# Run everything (all agents' tests) with the same writable caches / isolated artifacts
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\test-core.ps1 -Filter "FullyQualifiedName~IronManEnv.Tests."
```

There are also `scripts\test-core.cmd` / `scripts\test-core-isolated.cmd` double-click wrappers.
Useful parameters: `-Filter <xunit filter>` (both scripts), `-NoBuild` (test-core only),
`-Dotnet <path>` (defaults to the sibling `..\.tools\dotnet\dotnet.exe`).

What the scripts set: `DOTNET_CLI_HOME=.tools\dotnet-home`, `TEMP/TMP=.tools\tmp`,
`NUGET_PACKAGES=.tools\nuget`, `APPDATA=.tools\appdata\Roaming`, `LOCALAPPDATA=.tools\appdata\Local`,
`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`, `DOTNET_CLI_TELEMETRY_OPTOUT=1`, `DOTNET_NOLOGO=1`;
tests are built with `--artifacts-path .tools\qa-artifacts` and `-p:UseSharedCompilation=false` so
concurrent agent builds in the normal `bin/obj` do not collide.

The isolated fallback generates `.tools\qa-core-harness\IronManEnv.CoreTests.csproj` which links only
`src\IronManEnv\Core\*.cs` and `tests\IronManEnv.Tests\Core\*.cs` (test package versions mirror the
real test csproj; keep in sync if that file changes).

---

## 2. Test inventory — 318 cases, all in `tests/IronManEnv.Tests/Core/`

| File | Cases | Focus |
|---|---:|---|
| `PhraseNormalizerTests.cs` | 40 | null/empty/ignored-only, case, whitespace (NBSP, full-width, tabs), English/Arabic punctuation, Arabic harakat + tatweel + alef/yaa/taa-marbuta folding, mixed scripts, idempotence |
| `CommandMatcherTests.cs` | 62 | exact + embedded English/Arabic/mixed phrases; sentence embedding at start/middle/end; no match inside a longer word; longest embedded & longest exact preference; exact beats embedded; ambiguity (exact tie, equal-length embedded tie) → null; longer exact resolving an earlier tie; unknown/empty/null transcript → null; quick-target vs environment kinds (incl. same raw id); every voice match carries the raw phrase/transcript; clap counts unique/unknown/zero/negative/out of range; env with both voice & clap; clap-only and quick-only |
| `TriggerValidatorTests.cs` | 144 | empty defaults validate (no preset envs); fully populated valid settings; null settings/collections; hotkey blank; WhisperLanguage; inclusive bounds for all five integer trigger settings; ClapSensitivity bounds; quick target name/path/phrase/id; phrase collisions within one owner (case/punctuation/space/Arabic-normalized), across quicks, quick↔env, env↔env; substring phrases allowed; env name (case/trim duplicates), duplicate ids, missing both triggers, clap-only/voice-only valid, clap bounds 1..20, duplicate clap counts, missing-display enum; action name/id/kind/IfRunning; non-Comment targets; Comment target optional but name required; URL scheme accept http/https and reject ftp/file/javascript/mailto/chrome/ms-settings/relative/plain text/bare host; arbitrary inline commands and PowerShell code accepted; placement only Application, display required, fraction bounds (valid + 12 invalid rows), state enum; 60 extra environments + 60 extra quick targets still validate and match (no cap); 7-error accumulation test |
| `LayoutMathTests.cs` | 34 | ToPixels landscape/portrait/non-zero/negative origins, rounding (1366×768), clamping negative/oversized fractions, min 1 px, zero-size display; FromPixels landscape/portrait/non-zero/negative origins, clamping origin/size/overhang/near-edge, state + DisplayId; round-trips pixel→fraction→pixel and fraction→pixel→fraction |
| `ModelContractTests.cs` | 18 | defaults (empty envs/quick targets, clap opt-in, launch-new, placement defaults), unique ids, full ActionKind capability matrix, JSON round-trip (enum names, display labels, IfRunning, placement), hand-edited JSON with comments + trailing commas + camelCase + validated, `{}` defaults, `DeepClone` independence |
| `CoreRegressionTests.cs` | 20 | regression tests for the Core defects fixed during QA (see §4) |
| `CoreTestData.cs` | — | shared builders (helpers only) |

Total measured from the run log: **318 passed / 0 failed / 0 skipped**.

---

## 3. Results at time of writing

| Run | When (PT) | Result |
|---|---|---|
| Core-only isolated harness | 12:13, 12:25, 12:27 | **317 / 317** (first two runs), then **318 / 318 passed** after the final scale test |
| Real test project, Core filter | 12:20, 12:26, 12:27 | **317 / 317**, then **318 / 318 passed** after adding `ManyEnvironmentsAndQuickTargets_AreNotCapped` |
| Full real test project (all agents' tests) | 12:20 → 12:27 | **617 / 617**, **623 / 623**, then **624 / 624 passed** |
| Headless smoke (`--smoke-test`, lead-run, report `.tools\smoke-report.json`) | 12:16:45 | see below |
| Real Whisper model on synthesized WAVs (lead-run; not QA) | earlier | base model 148 MB downloaded; transcripts "Start bug bounty.", "Open Brave Browser.", "Open Calculator."; ~2.5–3.9 s CPU, language auto/en |

Smoke report (read back from `.tools\smoke-report.json`): `ok=true`, `environmentCount=0`,
`quickTargetCount=0`, `validationErrors=[]`, `speechModelReady=false`, `displayCount=4`,
`portraitCount=1`. Displays:

1. `\\.\DISPLAY1` — primary, landscape, 1920×1020 at (0,0)
2. `\\.\DISPLAY2` — landscape, 1920×1032 at (1920,0)
3. `\\.\DISPLAY6` — **portrait (flipped), rotation 270°, 1080×1872 at (3840,0)**
4. `\\.\DISPLAY7` — landscape, 1920×1032 at (4920,0)

That confirms: fresh settings contain no preset environments/layouts and validate; four active
displays are detected including the portrait (rotated) display with its work-area geometry. It does
not by itself prove the monitor's brand/EDID name or that a window can be placed on it (see §9).

**Live status note:** the full suite was in flux while other agents were adding tests: at 12:20 it was
617/617; at ~12:25 transient compile errors appeared (UI handlers mid-edit, and
`AppControllerTests.cs` using `SaveSettingsResult.ErrorList` which the lead then added to
`Core/Models.cs`); the full real test project compiled and **623/623 passed**, then after the last
validator scale test **624/624** (12:27); the default Core filter **318/318 passed** (12:27).
Re-run the commands in §1 if further changes land.

---

## 4. Core defects found and fixed during QA (regression tests in `CoreRegressionTests.cs`)

All of these were reproduced against the scaffold (`dae3255`) while the Core tests were being
written; the lead fixed them in the working tree in the same session and the regression tests now
pass. They are listed so the fixed behaviour is not accidentally lost.

| ID | Where | Input → expected → actual (before fix) | Fix now in tree | Regression test |
|---|---|---|---|---|
| DEF-1 | `Core/LayoutMath.cs` FromPixels | display 1920×1080 at (0,0), rect (1900,100,500,400) → should clamp without throwing and stay in display → **threw `ArgumentException`** (`Math.Clamp(x, 0, 1)` / `Math.Clamp(w, 0.02, 1-x)` had min 0.02 > max 1-x whenever the rect starts in the last 2% or beyond the right/bottom edge). | Lines 21–26: size clamped to 0.02..1 first, then origin clamped to `0..(1-w)` / `0..(1-h)`. Semantics: full size kept, origin slides back to fit. | `FromPixels_RectTouchingOrBeyondRightOrBottomEdge_ClampsWithoutThrowing` (6 rows), `…RectFullyRightOfDisplay…`, `FromPixels_RectOverhangingRightAndBottom_ShiftsOriginToFitTheFullSize`, `FromPixels_RectNearRightAndBottomEdge_SlidesBackSoItStaysInside` |
| DEF-2 | `Core/PhraseMatcher.cs` MatchSpeech | phrase `open chrome`, transcript `reopen chrome` → expected null → **matched** (embedded containment had no word boundary at the phrase start). | Line 56: `($" {heard} ").Contains($" {candidate.Normalized} ")` | `MatchSpeech_PhraseInsideALongerWord_DoesNotMatch` (6 rows), `MatchSpeech_MidWordPrefix_DoesNotMatch` |
| DEF-3 | `Core/PhraseMatcher.cs` MatchClapCount | envs A and B both `ClapCount=2`, `MatchClapCount(2)` → expected null (ambiguous) → **returned A** (FirstOrDefault). Validator blocks duplicates on save, so this is defence in depth. | Lines 82–84: take up to 2 non-null matches; return null unless exactly one. | `MatchClapCount_DuplicateCounts_IsAmbiguous` |
| DEF-4 | `Core/TriggerValidator.cs` | Comment action with a `Placement` → expected the "window placement is only valid for Application actions" error → **no error** (`continue` for Comment happened before the placement checks). | Placement checks now run before the Comment `continue` (lines 88–99). | `CommentActionWithPlacement_IsRejected` |
| DEF-5 | `Core/TriggerValidator.cs` | `Trigger.ClapSensitivity = double.NaN`, or `Placement.X/Y/Width/Height = NaN/Infinity` → expected error → **accepted** (NaN fails all `<`/`>` comparisons). | `!double.IsFinite(...)` checks at lines 21 and 92. | `NaNClapSensitivity_IsRejected`, `InfinityClapSensitivity_IsRejected`, `NonFinitePlacementFraction_IsRejected` (5 rows) |
| DEF-6 | `Core/TriggerValidator.cs` | hand-edited JSON with `VoicePhrases: null` (env or quick) or null entries in lists → expected validation error, not a crash → **NullReferenceException**; later null list entries were also unguarded. | Null-list and null-entry guards at lines 47, 52–57, 62, 67–70, 83. | `NullEnvironmentVoicePhrasesList_IsReportedNotThrown`, `NullQuickTargetVoicePhrasesList_IsReportedNotThrown`, `NullListEntries_AreReportedInsteadOfThrowing` |

Also fixed while QA ran (not Core defects, but observed build breakages that were corrected):
`GridLayout.cs` float→int `Padding` compile errors; missing `MainForm` partials; `IronManEnv.Tests.App`
namespace colliding with the Workspace tests' `App(...)` helper (production namespace renamed to
`IronManEnv.Runtime`).

---

## 5. Contract notes / residual risks (no open Core test failure)

1. **Hotkey syntax is validated outside `TriggerValidator`.** `TriggerValidator` only checks the
   hotkey is non-blank. `AppController.SaveSettingsAsync` also calls
   `HotkeyParser.TryParse(...)` (good), and startup handles a failed registration as a warning.
   Anyone calling `TriggerValidator.Validate` alone could still consider `NotAKey` valid.
2. **Latin diacritics are not folded.** `PhraseNormalizer` removes Arabic harakat/tatweel and folds
   alef/yaa/taa-marbuta, but `Café` stays `café` and does not equal `cafe`. If "diacritics" is meant
   to cover Latin accents too, this is a gap; Arabic diacritics are covered and tested.
3. **Target existence is not validated at save time** for Application/File/Folder/PS/Batch or the
   Whisper model path. At run time File/Folder/PS/Batch and fully-qualified Application paths are
   checked and produce readable errors; bare executable names are left to the shell. This looks
   intentional (portable configs) but means a save can succeed and the run later report not-found.
4. **Loaded settings are not re-validated.** `SettingsStore.Load` only parses/normalizes JSON and
   `AppController` accepts the result. Valid-but-semantically-invalid content (duplicate phrases,
   out-of-range sensitivity/timeouts) loads without warning and only fails at the next Save.
   Recommendation: validate after load and surface a warning (or back up + defaults).
5. **Display identity is the Windows device name** (`\\.\DISPLAY1`, `\\.\DISPLAY6`, …). These numbers
   are not stable across reconnecting/rearranging monitors (the smoke report already shows
   DISPLAY1,2,6,7). A placement saved for `\\.\DISPLAY6` may later mean a different physical
   monitor. Consider a stable id (monitor device path / EDID serial) if that matters to the user.
6. **`ReuseExisting` is per executable, not per document/arguments.** `FindExistingWindow` matches
   process name (and full path when the target is fully qualified; name only if `MainModule` is
   inaccessible). `notepad.exe notes.txt` with ReuseExisting may reuse any Notepad window. Acceptable
   if the option is understood as "one window per program"; worth stating in the UI/docs.
7. **`Command` is Windows PowerShell 5.1, not cmd.** `CommandLineBuilder.ForCommand` runs
   `powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "<target>"`; `&&` is not valid there.
   `ActionKind.SupportsArguments(Command)` is false and the dialog disables/clears Arguments, yet
   `UiHelpers.ActionKindText.TargetHint(Command)` says "…Use Arguments for its arguments." That
   hint is inconsistent with the dialog/runner; the target box must hold the whole command.
   (Cosmetic/doc inconsistency.)
8. Comment actions with a bogus `IfRunning` enum value still aren't flagged (the field is irrelevant
   for comments); Comment + Placement and Comment name are now validated.

---

## 6. Requirements audit (against the final clarifications)

Legend: ✅ supported per code inspection/tests · ⚠ supported with a caveat · ❌ not found / needs E2E.

| # | Requirement | Evidence (read-only) | Status |
|---|---|---|---|
| 1 | Every environment is user-created and editable; arbitrary number | `AppSettings.Environments` is an uncapped `List`; defaults empty (`Models.cs`, `SettingsStore.CreateDefaults`); `MainForm.Environments.cs` Add/Duplicate/Delete environment; validator has no count limit; tests assert empty defaults. | ✅ (no preset; UI editing code present; not GUI-exercised) |
| 2 | Name / layout / voice phrase(s) / clap count editable anytime | Environment editor: `EnvNameBox`, `EnvPhrasesBox` (one per line → `PhraseText.Parse`), `ClapEnableCheck` + `_clapCountNumeric` (1..20), missing-display combo, notes; layout per Application action: canvas drag/resize + percent numerics + display combo + state combo + Add/Remove; all mutations hit the draft and `Save` applies the full snapshot via `SaveSettingsAsync`. Validator tests cover ranges/duplicates. | ✅ by code; E2E save→restart→edit still to run |
| 3 | Voice phrase or configured clap count opens the linked environment | `CommandMatcher.MatchSpeech/MatchClapCount` (unit-tested incl. longest/ambiguity/Arabic); `TriggerService` feeds clap & VAD detectors, finalizes by clap count, transcribes voice, calls matcher; `AppController.HandleTriggerAsync` re-resolves the target by id and calls `WorkspaceRunner.RunEnvironmentAsync`. | ✅ matcher unit-tested; full mic→launch path needs E2E |
| 4 | No microphone while idle | `TriggerService` creates the capture only inside `ArmAsync → StartSession → BuildSession`; capture is stopped+disposed (`ReleaseCapture`) on timeout, cancel, clap match, before recognition, error and dispose; `AppController` ctor never arms; hotkey/tray "Listen Now" are the only paths to `ArmAsync`. | ✅ by code review (no real mic test performed, per instructions) |
| 5 | Local-only, no recordings | Audio is in-memory only: `TriggerService.OnDataAvailable` builds `WaveAudioBuffer.CreateWhisperWav(utterance)` (`byte[]`), `WhisperSpeechRecognizer` uses a `MemoryStream`; grep found no audio file writes (only the smoke report JSON). `WhisperSpeechRecognizer` has no network. Network exists only in `WhisperModelManager.EnsureModelAsync`, invoked only by the user's "Download / prepare local model" button; model goes to `<data>\models\ggml-base.bin` via `.part`. Transcripts are only in-memory + tray balloon (truncated), not written to disk. | ✅ by inspection (no recording files; model download is the only network use) |
| 6 | Per-program choice: reuse existing vs launch new | `EnvironmentAction.IfRunning` (`ExistingWindowBehavior.LaunchNew` default / `ReuseExisting`); `ActionDialog` combo enabled for Application only; `WorkspaceRunner.RunApplicationAsync` reuses an existing matching window (and applies placement to it) or starts a new process; validator accepts both. | ✅ code + dialog; caveat §5.6 (per executable, not per document) |
| 7 | Arbitrary scripts/commands allowed as configured actions | `ActionKind` Application/File/Folder/Url/PowerShellScript/BatchScript/Command/Comment; validator only requires a non-empty target for non-comment kinds; `CommandLineBuilder` builds PowerShell inline (`Command`), `-File` scripts, batch via `cmd /d /s /c`, applications via shell, URLs re-checked http/https; `ActionDialog` exposes all kinds with target/args/working dir; smoke/unit tests in Workspace. | ✅ |
| 8 | No preset Bug Bounty layout | `AppSettings`/`EnvironmentProfile` initializers create empty collections, `ClapCount` null; `SettingsStore.CreateDefaults` returns empty settings; grep finds no preset/seed; tests `EmptyDefaults_ValidateWithZeroErrors_AndContainNoPresetEnvironments`, `AppSettings_Defaults_HaveNoPresetEnvironmentsOrQuickTargets`; smoke report environmentCount=0, quickTargetCount=0, validationErrors=[]. | ✅ verified (tests + smoke) |
| 9 | 4 detected displays incl. portrait Philips usable | `WindowsDisplayService` enumerates all active monitors with `EnumDisplayMonitors`, work area `rcWork` in physical px (thread set PerMonitorV2), rotation from `EnumDisplaySettings`, portrait flag, EDID 0xFC monitor name; `LayoutGeometry`/`LayoutMath` map arbitrary virtual geometry incl. negative X and portrait; `LayoutCanvas` draws all usable displays. Smoke report: displayCount 4, portraitCount 1, DISPLAY6 rotation 270° 1080×1872 at (3840,0). | ✅ detection verified; ⚠ monitor brand not in report; actual launch/placement on the portrait display not exercised here |

---

## 7. Read-only review notes for the other modules (as of ~12:20)

### Audio (`Audio/TriggerService.cs`, `AudioCapture.cs`, `SpeechActivityDetector.cs`, `ClapDetector.cs`, `Whisper*.cs`, `WaveAudioBuffer.cs`)
- Capture is only constructed in `BuildSession` from `ArmAsync`; `WaveInAudioCapture` opens NAudio's
  `WaveInEvent` in `Start()` only and `Stop()`/`Dispose()` closes it. `TriggerService.ReleaseCapture`
  is idempotent and is called on every terminal path. Clap-complete / speech-complete terminal work
  is handed to `Task.Run` so NAudio's capture thread is not stopped from inside its own callback.
- Privacy: no audio writes; transcript stays in memory / balloon. Model download is explicit-only.
  `WhisperSpeechRecognizer` caches only the factory; one transcription at a time via semaphore; a
  cancelled/disposed service's in-flight result is discarded (`FinishRecognition` checks session
  identity).
- Low-risk observations:
  - `OnDataAvailable` catch → `FailListening` → `ReleaseCapture` runs on the NAudio capture thread;
    `WaveInAudioCapture.Stop()` waits up to 2000 ms for that same recording thread to exit
    (`AudioCapture.cs:168`) before `_waveIn.Dispose()`. Only on an unexpected audio-processing
    exception; could stall a couple of seconds / is an error-path re-entrancy hazard. Consider
    handing failure cleanup to the thread pool like the normal terminal paths.
  - After speech ends, the capture is released at the start of the `Task.Run`'d
    `RunRecognitionAsync` (`TriggerService.cs:584`); under thread-pool starvation the mic could stay
    open briefly after the utterance. Normal latency only.
  - `Session.TimeoutCts`/`SessionCts` are not disposed (managed leak only).
  - `ResolveTargetClapCount` uses the largest configured count, but `ClapDetector` finalizes any
    sequence after `FinalizeDelayMs` (not only at the target), so lower counts still resolve.

### Workspace (`CommandLineBuilder.cs`, `WorkspaceRunner.cs`, `WindowsWindowService.cs`, `WindowsDisplayService.cs`, `WorkspacePreflight.cs`, `WorkspacePlatform.cs`, `Win32.cs`)
- Quoting: `QuoteArgument` implements the CommandLineToArgvW rules (backslash runs + quotes);
  `BuildPowerShellScriptArguments` = `-NoProfile -ExecutionPolicy Bypass -File "<script>" <args>`;
  `BuildBatchScriptArguments` = `/d /s /c ""<script>" <args>""` (the documented cmd quoting pattern
  for paths with spaces, non-ASCII and metacharacters). Command is PowerShell inline. No unsafe
  interpolation found; argument strings are the user's configured values by design.
- Run-time re-checks: URL scheme http/https is checked again in `RunActionAsync`; File/Folder/PS/
  Batch existence is checked; fully-qualified missing Application paths fail fast so ShellExecute
  does not show its own missing-file dialog. `WorkspaceRunner` never throws (all failures become
  result errors/warnings).
- Missing-display preflight: CancelIfMissing aborts the whole environment before launching anything;
  LaunchAvailable skips only the affected positioned action. `ConfirmBeforeRun` declined stops the
  run; confirmation failure stops. Display id comparison case-insensitive.
- Placement: Normal → `SetWindowPos` + up to 3 verify attempts (2 px tolerance); Maximized → move to
  target display then `ShowWindow(SW_SHOWMAXIMIZED)`, verify center + work-area size (≤16 px pad);
  Minimized → `SW_SHOWMINNOACTIVE`. Wait for window: launched process first, then a new usable
  window of the same executable (launcher/single-instance hand-off), bounded 10 s.
- Low-risk notes: `GetWindowRect` includes DWM invisible borders, so the visible window can be a few
  pixels smaller than the requested rect (the verify uses the same rect so it passes); the "new
  window of same exe" heuristic can pick another window of the same executable; reuse matching is
  per executable (§5.6).
- `WindowsDisplayService` is read-only; thread-level PerMonitorV2 context restored in `finally`;
  no settings written.

### Persistence (`SettingsStore.cs`)
- `Save`: serialize → temp file in the same directory with WriteThrough/flush → `File.Replace`
  fallback `File.Move(overwrite)`; on error temp deleted and exception rethrown (controller reports).
  `Normalize` fills null collections/strings, generates missing ids, drops null entries/phrases and
  rebuilds `DisplayLabels` with the case-insensitive comparer (so JSON round-trip no longer loses
  the comparer).
- `Load`: missing file → empty defaults, no warning; unreadable → defaults + warning + file left
  in place; invalid JSON → moved to `settings.invalid-<timestamp>.json`, defaults + warning.
- Gap: no `TriggerValidator.Validate` after a successful parse (see §5.4).

### UI (`MainForm*.cs`, `ActionDialog.cs`, `LayoutCanvas.cs`, `LayoutGeometry.cs`, `UiHelpers.cs`)
- Draft model: `_draft` is a deep clone; `SaveAsync` hands the controller another `DeepClone`; on
  success it reloads the applied (normalized) settings when `_draftRevision` is unchanged, otherwise
  keeps newer edits and marks dirty; failed saves show `result.Errors` in the error box and leave
  the draft unsaved; Save is disabled while saving; external settings changes are deferred during
  modals/saves, and unsaved edits are kept with a warning. Controller events are marshalled to the
  UI thread. Tray/exit/cleanup paths unsubscribe and dispose the tray.
- Editing coverage matches §6: environment general (name/phrases/clap/notes/missing-display),
  actions list with Add/Edit/Delete/Move up-down, `ActionDialog` clone-on-OK/cancel-leaves-unchanged,
  layout canvas drag/resize + numeric percent fields with clamping (min 3%) + display/state combos +
  Add/Remove-from-layout, quick targets add/duplicate/delete with name/path/arguments/working
  directory/phrases, settings tab hotkey/timeouts/sensitivity/language/model override/model
  download button/display refresh.
- New environment default `ClapCount` is null (clap opt-in); new/duplicate names are uniquified;
  `LayoutIncludeButton` never adds a placement without a user click.
- Low-risk notes: `UiHelpers.ActionKindText.TargetHint(Command)` wording (§5.7); the UI clamps
  out-of-range numeric fields for display without rewriting the stored draft value, so a
  hand-edited invalid value is reported by Save validation rather than silently fixed (that is
  reasonable, just noting it).

### Runtime/AppController (`App/AppController.cs` — namespace `IronManEnv.Runtime`, `App/HotkeyManager.cs`, `Program.cs`, `App/SmokeTestRunner.cs`, `App/SpeechModelSmokeRunner.cs`)
- `SaveSettingsAsync`: clone → `TriggerValidator.Validate` + `HotkeyParser.TryParse` → canonicalize
  hotkey → register new hotkey before saving (old restored if register/save fails) → save → swap
  pipeline (new recognizer/service with new snapshot; old unsubscribed + Cancel + DisposeAsync +
  recognizer disposed) → reload displays → raise SettingsChanged/DisplaysChanged + Idle state
  message ("microphone is off").
- `ArmListeningAsync`: refuses when nothing is configured; refuses when the speech model isn't ready
  unless at least one environment has a clap count; errors surfaced via notifications.
- `HandleTriggerAsync`: serialized with a semaphore, re-resolves the target id from current
  settings, runs quick target / environment, always raises a result notification; confirmation
  dialog posted to the UI SynchronizationContext with default No (fails closed if no UI context).
- `Program`: single-instance mutex, unhandled-exception logging to `<data>\logs\errors.log`
  (exceptions only — no transcripts), `--smoke-test` path runs before any UI/mic/hotkey setup.

---

## 8. Still needs end-to-end verification (not done by QA; instructions forbid GUI automation / real mic)

1. Real launch + placement on the four displays incl. the portrait Philips: window actually found,
   moved, resized; maximize on target monitor; taskbar/work-area respect; DPI scaling; drag across
   displays in the canvas; cancel-if-missing vs launch-available with a display disconnected.
2. Real microphone gating: no mic device opened before arming (Resource Monitor / device LED),
   timeout and Cancel close capture promptly, one capture per arm, clap counts 1..20 finalize,
   clap sound never reaches the VAD, English + Arabic + mixed phrases transcribed and matched,
   "Heard …" no-match message.
3. UI save/apply flow by hand: add/edit/duplicate/delete environments & quick targets, edit name,
   phrases, clap count, layout; invalid saves show errors and persist nothing; successful save
   reloads; restart persists; two edits + save race keeps newer edits; tray X hides, Exit exits.
4. Real `ReuseExisting` vs `LaunchNew` per program; per-program reuse semantics with multiple
   documents; `ReuseExisting` when no window exists (should launch new — verify).
5. Hotkey registration (including conflicts), tray "Listen Now"/"Cancel Listening", single instance.
6. Explicit local model download + Whisper transcription; custom model override path; offline
   behavior before the model is present.
7. Final full `dotnet test` once all agents' tests are settled (see §3 live status) and the app's
   own `--smoke-test` re-run with `$env:DOTNET_ROOT` pointing at the local .NET 8 toolchain.
8. Confirm the detected portrait monitor is the expected Philips model (EDID `MonitorName` is read
   by `WindowsDisplayService` but not included in the smoke report).
