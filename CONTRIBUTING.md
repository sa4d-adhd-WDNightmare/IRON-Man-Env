# Contributing to IRON-Man-Env

Thanks for helping improve IRON-Man-Env. This project is a Windows desktop utility built with
C#/.NET 8, WinForms, NAudio and Whisper.net. Keep changes small, tested and privacy-preserving.

## Before you start

- Read [README.md](README.md) and the developer map [dev-explanation.html](dev-explanation.html).
- Use Windows 10/11 x64 and the .NET 8 SDK.
- For questions about a bug, open an issue with the bug-report form. For security problems,
  follow [SECURITY.md](SECURITY.md) instead of opening a public issue.
- The app must remain local: do not add telemetry, cloud speech processing, always-on microphone
  capture, or hidden audio persistence.

## Set up

```powershell
dotnet restore IRON-Man-Env.sln
dotnet build IRON-Man-Env.sln -c Release
dotnet test tests\IronManEnv.Tests\IronManEnv.Tests.csproj -c Release
dotnet run --project src\IronManEnv\IronManEnv.csproj -c Release
```

If the SDK is provided by the prepared workspace rather than installed on `PATH`, use:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\test.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\start-from-source.ps1
```

The helper scripts keep workspace-only caches outside the repository. `scripts\common.ps1`
explains how the SDK and caches are located.

## Project rules

1. **Respect the layers.** `Core` must not depend on UI/audio/Windows APIs. `UI` depends on
   `IAppController` (in `Core`), not on concrete `Runtime`, `Audio` or `Workspace` classes.
   `Runtime` composes the services; `Audio` and `Workspace` depend only on `Core`.
2. **No duplicate source trees.** Production code lives under `src\IronManEnv\` and tests under
   `tests\IronManEnv.Tests\`. Put generated release files under `dist\` (ignored); never commit
   `bin/`, `obj/`, `.tools/`, `dist/` or large models.
3. **Keep tests beside the feature they protect.** Mirror the source folder in the test project
   (`Audio`, `Core`, `Persistence`, `Runtime`, `UI`, `Workspace`).
4. **No unsolicited network calls.** The only network operation allowed in production is the
   explicit local model download in `Settings`. Audio stays in memory.
5. **Validate settings in `TriggerValidator` and `AppController.SaveSettingsAsync`.** Do not
   persist a trigger/hotkey/layout that has not passed validation.
6. **Update docs with behaviour.** If a user-facing control changes, update the relevant
   screenshot in `docs\screenshots\raw\`, regenerate the annotated images and guide, and update
   `README.md` / the Arabic guide where needed.

## Adding a feature

1. Create a branch such as `feat/action-history` or `fix/clap-timeout`.
2. Make the smallest coherent change. Keep public contracts in `Core/Contracts.cs` or
   `Core/Models.cs` stable unless the change is intentional.
3. Add unit tests for pure logic. Use fakes for audio capture, speech recognition and window
   placement; do not rely on the real microphone or move the user's open windows in automated tests.
4. Run the full suite:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File scripts\test.ps1
   ```
5. If the UI changes, regenerate documentation assets from the repository root:
   ```powershell
   python scripts\docs\generate_arabic_screenshots.py
   python scripts\docs\pack_arabic_guide.py
   ```
   Python 3 with Pillow is needed only for regenerating these docs, not for building or running the app.
6. For a release build:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1 -ModelPath <path-to-ggml-base.bin>
   ```
   Then verify the produced ZIP and record the SHA-256 from `dist\SHA256SUMS.txt`.
7. Update `CHANGELOG.md` if users will notice the change.

## UI and style

- Follow `.editorconfig` (UTF-8, LF, 4 spaces for C#/PowerShell/Python).
- Keep user-facing UI strings in English and clear; Arabic docs live under `docs/`.
- Use `async`/`await` for transcription, launching sequences and file/model I/O. Never block the
  WinForms UI thread.
- Marshal controller/service events to the UI thread before touching controls.
- Preserve error messages: they are shown in the status/error panel or tray notification.

## Pull request checklist

- [ ] Build passes with 0 warnings (`dotnet build IRON-Man-Env.sln -c Release`).
- [ ] Full test suite passes (`scripts\test.ps1` or `dotnet test`).
- [ ] Privacy guarantees remain intact (no always-on mic, no audio writes, no cloud speech).
- [ ] User-facing changes are documented and images regenerated if needed.
- [ ] No binaries, caches, secrets, audio or personal configuration are staged.
- [ ] `CHANGELOG.md` updated when appropriate.

By submitting a contribution you agree that it may be distributed under the project's license
(the project owner should choose and add a `LICENSE` file before public release).

