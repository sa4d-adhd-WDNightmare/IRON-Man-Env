# IRON-Man-Env

A private, shortcut-armed voice and clap launcher for Windows. Create your own environments, link each one to voice phrases and/or a clap count, arrange its windows across your real monitors, and let IRON-Man-Env prepare everything when you ask.

**Version:** 0.1.0 (first working MVP)  
**Platform:** Windows 10/11 x64  
**Status:** ready for hands-on testing; see [Verification and known limits](#verification-and-known-limits)  
**License:** [MIT](LICENSE)

> The app ships **empty**. There is no preset "Bug Bounty" environment, phrase, clap count, or layout. The screenshots use a temporary demo configuration that exists only for UI testing.

**Arabic illustrated HTML guide (offline, with annotated screenshots and arrows):** [docs/IRON-Man-Env-Guide.ar.html](docs/IRON-Man-Env-Guide.ar.html)

**Developer project map (Arabic HTML — folders, architecture, where to edit what):** [dev-explanation.html](dev-explanation.html)

## Contents

1. [Install and start (portable build)](#1-install-and-start-portable-build)
2. [Create your first environment](#2-create-your-first-environment)
3. [Daily use](#3-daily-use)
4. [Customization reference](#4-customization-reference)
5. [Settings reference](#5-settings-reference)
6. [Data, maintenance, and uninstall](#6-data-maintenance-and-uninstall)
7. [Privacy and safety](#7-privacy-and-safety)
8. [Screenshots](#8-screenshots)
9. [Verification and known limits](#verification-and-known-limits)
10. [Development: run from source, build, and test](#10-development-run-from-source-build-and-test)
11. [Credits and next steps](#11-credits-and-next-steps)

---

## 1. Install and start (portable build)

### Requirements

- Windows 10 or Windows 11, x64.
- A working microphone and permission for desktop apps to use it.
- Nothing else: the portable package includes the .NET 8 runtime and the local multilingual Whisper speech model. No installer, Python, database, or internet connection is required.

### Start the app

1. **Extract the ZIP completely.** Keep everything together: `IRON-Man-Env.exe`, its DLL/runtime files, `runtimes\`, and `models\ggml-base.bin`. Do not run the executable from inside the ZIP preview.
2. **Start `IRON-Man-Env.exe`** from the extracted folder:
   ```
   IRON-Man-Env-win-x64\IRON-Man-Env.exe
   ```
   The extracted folder contains `IRON-Man-Env.exe`, `runtimes\`, `models\ggml-base.bin`, `README.md`, and `docs\`.
3. **Allow microphone access** if Windows asks, or enable it beforehand in **Windows Settings → Privacy & security → Microphone → Let desktop apps access your microphone**. The microphone is not opened until you press the shortcut or choose **Listen Now**.
4. The app opens on the **Settings** tab and adds an icon to the notification area (system tray). The header should show:
   - `Idle — mic off`
   - `Displays: 4` on this machine
   - `Speech model: ready`
   - `Hotkey: Ctrl+Alt+Space`

### Good to know before you start

- If a startup notice says the shortcut is already in use, pick another combination on the **Settings** page and click **Save**.
- Clicking the window's **X** hides IRON-Man-Env in the tray; it does **not** exit. Reopen it from the tray icon. To exit completely, right-click the tray icon and choose **Exit**.
- The app does not add itself to Windows startup automatically. Start it manually when you want to use it.
- If Windows SmartScreen appears because the archive came from the internet, continue only if you trust the build you received.

---

## 2. Create your first environment

The app starts with no environments. This walkthrough adds one from scratch; the names below are only suggestions.

1. **Add an environment.** Open **Environments → Add**.
2. **Describe how it is triggered.**
   - Enter a **Name**.
   - Enter **Voice phrases**, one per line. Capitalization, punctuation, spacing, and Arabic diacritics are normalized when matching.
   - Optionally tick **Enable clap trigger** and choose a count from 1 to 20. The clap trigger is off for a new environment until you tick it.
   - Choose **Missing displays** behavior (see [Missing displays](#missing-displays)).
   - Add optional notes if useful.
3. **Add actions.** Open the **Actions** sub-tab inside the environment and choose **Add**. In the action dialog:
   - Enter an action name.
   - Choose the action **Kind**, such as **Application**, **File**, **Folder**, **URL**, or a script/command kind.
   - Set the target path/URL/command and optional arguments or working folder where the chosen kind allows them.
   - For an **Application**, choose **LaunchNew** or **ReuseExisting**.
   - Tick **Include in layout** if you want to position its window on a monitor. This creates its placement; you choose the exact position in the next step.
   - Optionally choose **Confirm before run**, **Run hidden**, or notes. Click **OK**.
4. **Design the layout.** Open the **Layout** sub-tab:
   - Select the environment and the window if needed.
   - Choose its **Display** and **Window state** (`Normal`, `Maximized`, or `Minimized`).
   - Drag the blue window rectangle to move it, or drag its bottom-right handle to resize it. You can also type **X %**, **Y %**, **Width %**, and **Height %**.
5. **Save and test.** Click **Save**. Then right-click the tray icon and choose **Listen Now** (or press `Ctrl + Alt + Space`). The header changes to **Listening**. Say one of your configured phrases, or stay silent and clap the configured number of times. When a command matches, the target environment or quick target starts and the state returns to **Idle — mic off**.

Nothing is finalized until **Save** succeeds. You can return later and edit the name, phrases, clap count, actions, or layout at any time.

---

## 3. Daily use

### Trigger a command

1. Press the global shortcut (`Ctrl + Alt + Space` by default) or choose **Listen Now** from the tray menu.
2. Wait for **Listening** in the header. The microphone is open only for this one-shot session.
3. Either:
   - **Say** a configured phrase for an environment or quick target, or
   - **Clap** the number assigned to an environment when no speech is present.
4. On a match, the microphone closes and the environment/program is launched.

### Cancel and timeout

- Press the shortcut again while armed, or choose **Cancel Listening** from the tray.
- With no usable speech or clap sequence, the session ends automatically at **Listening timeout** (8000 ms by default).
- After a command, cancellation, timeout, or error, the state always returns to **Idle — mic off**.

### If recognition is not working well

- **Voice missed or wrong:** check the selected microphone in Windows and the **Whisper language** setting (`auto`, `en`, `ar`, etc.); adjust **Speech end silence** or **Minimum speech duration**. Use additional voice phrases as aliases.
- **Claps missed or false-triggered:** adjust **Clap sensitivity**, **Clap finish delay**, and **Minimum gap between claps** in Settings, then save.
- **Nothing opens:** check the status line/notification, confirm the environment has an enabled action, and make sure the target path exists.
- **Shortcut does nothing:** another program may already own it. Pick a different combination in Settings and save.

---

## 4. Customization reference

### Environments

Create as many environments as you want; duplicate, rename, edit, or delete them at any time.

| Field | Meaning |
|---|---|
| Name | The environment label shown in the app. Names must be unique. |
| Voice phrases | One or more editable phrases, one per line. A phrase is matched exactly after normalization or at word boundaries within a longer sentence. |
| Clap trigger | Optional. Enable it and choose a count from 1 to 20. |
| Missing displays | `CancelIfMissing` (default) or `LaunchAvailable`. |
| Notes | Free-form local notes. |

A voice phrase and a clap count must each be unambiguous: the same normalized phrase or clap count cannot belong to two environments or quick targets. Validation messages are shown above the Save bar and nothing is saved until conflicts are fixed.

### Actions

Add any number of actions to an environment, reorder them with **Up/Down**, enable or disable each one, and edit them whenever you like. Actions run in list order.

| Action kind | What it does |
|---|---|
| **Application** | Launches an `.exe` path with optional arguments. Supports window placement and reuse-existing behavior. |
| **File** | Opens a file through its Windows file association. |
| **Folder** | Opens a folder in File Explorer. |
| **URL** | Opens an `http://` or `https://` address in the default browser. |
| **PowerShell script** | Runs a `.ps1` file using `powershell.exe -NoProfile -ExecutionPolicy Bypass -File`, with optional arguments and working folder. |
| **Batch script** | Runs a `.cmd`/`.bat` file using `cmd.exe /d /s /c`, with optional arguments and working folder. |
| **Command** | Runs a complete inline Windows PowerShell 5.1 command placed in the Target field. Arguments are not used for this kind. |
| **Comment** | A named reminder/no-op step. |

For script and command actions you can also set **Run hidden**, **Working folder**, and **Confirm before run**. The app runs actions with your current Windows privileges; it does not silently elevate to administrator.

#### Already-open programs

For each **Application** action choose:

- **LaunchNew** — always start a new instance/window.
- **ReuseExisting** — find an existing visible window for that executable and move it into your layout instead of launching a duplicate. If none is found, it launches the program.

`ReuseExisting` matches per executable/process, not per document or argument. See [Known limits](#known-limits).

### Visual multi-monitor layout

- The app detects the actual connected displays whenever it runs. The Layout editor shows their real relative positions, usable work areas, scaling, and rotation.
- A placed window is stored as fractions of its target display's usable work area, so the layout adapts to resolution and scaling changes on that display.
- Drag a window within or between displays, or use its numeric fields.
- Every rectangle is kept inside its display. Portrait monitors, including flipped portrait, are drawn as portrait and receive normal physical pixel coordinates.

Displays detected during the build on this machine:

| Display ID | Orientation | Usable work area | Rotation |
|---|---|---|---|
| `\\.\DISPLAY1` (primary laptop output) | Landscape | 1920 × 1020 | 0° |
| `\\.\DISPLAY2` | Landscape | 1920 × 1032 | 0° |
| `\\.\DISPLAY6` | **Portrait (flipped)** | 1080 × 1872 | 270° |
| `\\.\DISPLAY7` | Landscape | 1920 × 1032 | 0° |

Display numbers are assigned by Windows. IRON-Man-Env never chooses or applies a layout on its own; only the placements you configure are used.

### Missing displays

Each environment chooses one behavior when a display used by its layout is not connected:

- **CancelIfMissing** (default) — check all required displays before launching anything. If one is missing, open nothing and report which action/display needs attention.
- **LaunchAvailable** — launch everything that does not depend on the missing display, skip positioned windows that do, and report what was skipped.

### Quick Targets

Quick targets open a single program directly by voice, without an environment or layout. Each quick target has a name, executable path, optional arguments/working folder, and one or more editable voice phrases. For example, you could map both "open brave browser" and "open brave" to your Brave `.exe` path.

---

## 5. Settings reference

All settings are editable in the **Settings** tab and apply after **Save**.

| Setting | Default | Notes |
|---|---:|---|
| Global shortcut | `Ctrl+Alt+Space` | Requires Ctrl/Alt/Shift/Win plus a key, or a function key. |
| Listening timeout | 8000 ms | Maximum length of one armed session. |
| Clap finish delay | 650 ms | Quiet time after claps before the count is finalized. |
| Minimum gap between claps | 170 ms | Filters the tail of the same clap. |
| Clap sensitivity | 0.60 | Range 0.05–1.00; higher reacts to softer claps. |
| Speech end silence | 800 ms | How long silence ends an utterance. |
| Minimum speech duration | 180 ms | Short sounds below this are ignored as speech. |
| Whisper language | `auto` | Use `en`, `ar`, or another Whisper language code to force one. |
| Model override | empty | Uses the bundled model, or the downloaded model in app data as described below. |

The Settings page also provides:

- **Refresh displays** — re-read the connected monitors.
- **Download / prepare local model** — explicitly download the multilingual `ggml-base.bin` model when the resolved model is missing. No model is downloaded automatically.

**Data locations used after a Save:**

| Item | Location |
|---|---|
| Settings | `%LOCALAPPDATA%\IRON-Man-Env\settings.json` |
| Bundled model | `<extracted folder>\models\ggml-base.bin` |
| Model downloaded by the app | `%LOCALAPPDATA%\IRON-Man-Env\models\ggml-base.bin` |
| Error log (unhandled exceptions only) | `%LOCALAPPDATA%\IRON-Man-Env\logs\errors.log` |

Set the environment variable `IRON_MAN_ENV_DATA_DIR` before starting the app to use a different settings/data directory. The app prefers an already-downloaded local model in app data; otherwise it uses a model bundled with the portable folder.

---

## 6. Data, maintenance, and uninstall

- **Back up your setup:** copy `%LOCALAPPDATA%\IRON-Man-Env\settings.json` while the app is closed.
- **Reset settings:** exit from the tray, then move or delete `%LOCALAPPDATA%\IRON-Man-Env\settings.json`. The app starts empty again.
- **Move the app:** move the whole extracted folder; keep its files together. Settings stay in `%LOCALAPPDATA%` unless you use `IRON_MAN_ENV_DATA_DIR`.
- **Uninstall:** exit from the tray and delete the extracted folder. Optionally delete `%LOCALAPPDATA%\IRON-Man-Env` to remove your settings and downloaded models.

---

## 7. Privacy and safety

- **No always-on microphone.** No capture object is open while idle in the tray. The microphone is opened only by the global shortcut or tray **Listen Now**, for one bounded one-shot session.
- **One-shot capture.** After a match, cancellation, timeout, or error, capture is stopped and the state returns to Idle.
- **Local, memory-only speech processing.** Captured PCM is processed in memory, placed in an in-memory WAV image for Whisper.net, transcribed locally, and never written to disk by IRON-Man-Env.
- **No cloud speech service.** The only network operation is the explicit, optional Whisper model download in Settings. The portable build already includes the model.
- **Configured commands only.** A transcript or clap count only selects an environment or quick target you configured. Free speech is never interpreted by an AI into arbitrary shell commands. You can deliberately configure PowerShell, batch, or inline command actions yourself.
- **Confirmation option.** Any action can require a Yes/No confirmation (default answer: No). The setting is per action.
- **Minimal local logs.** Unhandled exception details may be written to the error log; transcripts and audio are never logged.

---

## 8. Screenshots

These screenshots use an isolated, test-only demo configuration; the example environment shown exists only for those renders.

### Environments editor

![Environments editor](docs/screenshots/raw/environments.png)

### Actions editor

![Actions editor](docs/screenshots/raw/actions.png)

### Layout editor

![Layout editor with four displays](docs/screenshots/raw/layout.png)

### Quick Targets editor

![Quick Targets editor](docs/screenshots/raw/quick-targets.png)

### Settings

![Settings](docs/screenshots/raw/settings.png)

---

## 9. Verification and known limits

### Checks completed against the final build

| Check | Result |
|---|---|
| Release build / portable publish | 0 warnings, 0 errors |
| Full automated test suite | **625 passed, 0 failed, 0 skipped** |
| Packaged headless smoke test (`--smoke-test`) | `ok=true`; empty defaults; 0 validation errors; **4 displays**, **1 portrait** (1080×1872, rotated 270°) |
| Bundled model readiness | `speechModelReady=true` in the portable build |
| Real local Whisper transcription of synthesized 16 kHz speech | Exact transcripts: "Start bug bounty.", "Open Brave Browser.", "Open Calculator." — about 2.5–4.3 s on CPU |
| Real default microphone check (`--mic-smoke-test`) | Input opened, state Listening, cancelled, returned to Idle, no capture errors |
| UI rendering and close behavior | All five pages rendered; clicking the window close button hid it to the tray and kept the process running |
| Published executable live start | Main window opened and stayed responsive; no startup error |

### Known limits

This is an MVP. These items should be checked with real use and improved in later iterations.

- **No real clapping/speaking end-to-end through a physical microphone has been exercised yet.** Detectors and pipeline transitions are unit-tested on synthetic audio; the real microphone open/release path and real Whisper transcription were verified separately. You may need to tune clap sensitivity and speech thresholds for your microphone and room.
- **Real application windows have not yet been moved across all four displays by automated tests.** Display enumeration, layout math, argument quoting, launch planning, window discovery, reuse logic, and placement requests are tested with fakes/unit tests. UWP windows, elevated apps, launchers that hand off to another process, or apps that enforce minimum sizes may behave differently.
- **Real mouse drag/resize gestures and actual hotkey keypresses were not UI-automated.** Geometry and hit logic have unit tests and the UI was rendered; test mouse dragging, tray clicks, and shortcut delivery manually first.
- **Display IDs come from Windows** (`\\.\DISPLAYn`). Reconnecting or rearranging monitors can change the number; a saved placement may then report a missing display. Use **Refresh displays** and reassign if needed.
- **ReuseExisting is per executable, not per document.** Two Notepad actions with different files match the same Notepad process and can pick an existing Notepad window. Use LaunchNew where per-document windows matter.
- **Command actions run in Windows PowerShell 5.1**, not PowerShell 7 or `cmd`. `&&` is not a valid separator there; use `;` or a script file.
- **Latin accents are not folded** in phrase matching; Arabic diacritics, tatweel, and alef/yaa/taa-marbuta variants are normalized. Add alternate phrases if needed.
- **Window rectangles use Windows outer window bounds**; visible content can be slightly smaller because of window borders.
- No auto-start-with-Windows option, profile import/export, or dark native editor controls yet.

---

## 10. Development: run from source, build, and test

### Prerequisites

- Windows 10/11 x64
- [.NET 8 SDK (x64)](https://dotnet.microsoft.com/download/dotnet/8.0)
- PowerShell

### Run from source

Open PowerShell in the project root (the folder containing `IRON-Man-Env.sln`):

```powershell
dotnet --version
dotnet restore IRON-Man-Env.sln
dotnet run --project src\IronManEnv\IronManEnv.csproj -c Release
```

A source run does not automatically include the model from the portable folder. On the first run, open **Settings** and choose **Download / prepare local model**. It downloads the approximately 148 MB multilingual model once to `%LOCALAPPDATA%\IRON-Man-Env\models\ggml-base.bin`. This is the only network operation the app performs. Later runs reuse the downloaded model.

**Prepared workspace shortcut:** in this workspace the .NET SDK is not on the system `PATH`. From the project root, this helper uses the workspace SDK when present, otherwise a system-installed `dotnet`, and starts the source build:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\start-from-source.ps1
```

When the helper uses the workspace-local SDK, it uses the sibling external workspace cache `..\.tools\iron-man-env\` for app data, build state and the cached local model — outside this repository. A normal clone with the .NET SDK on `PATH` uses your regular SDK, app data and user caches instead.

### Build, test, and publish

```powershell
dotnet restore IRON-Man-Env.sln
dotnet build IRON-Man-Env.sln -c Release
dotnet test tests\IronManEnv.Tests\IronManEnv.Tests.csproj -c Release

# Self-contained portable folder (includes the .NET runtime; copy the model manually, see below)
dotnet publish src\IronManEnv\IronManEnv.csproj -c Release -r win-x64 --self-contained true -o dist\IRON-Man-Env-win-x64
```

To reproduce the shipped portable folder, place `ggml-base.bin` in `dist\IRON-Man-Env-win-x64\models\` after publishing. The model URL used by the app is:

```
https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.bin
```

In this prepared workspace, run the complete test suite with Windows PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\test.ps1
```

Or rebuild the portable release (app + bundled model + README + docs, as one ZIP) with:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1
```

`scripts\common.ps1` is the shared SDK/cache locator used by the other scripts. It automatically uses `..\.tools\dotnet\dotnet.exe` when present, otherwise `dotnet` on `PATH`. No global tools or admin rights are needed.

See [dev-explanation.html](dev-explanation.html) for the full developer map and [docs/QA-Report.md](docs/QA-Report.md) for the QA audit, test inventory, defect history, and residual risks.

### Project structure

```
IRON-Man-Env/
  .github/
    ISSUE_TEMPLATE/            bug report and feature request forms
    pull_request_template.md
    workflows/ci.yml           Windows restore, build, test and publish check
  docs/
    IRON-Man-Env-Guide.ar.html complete Arabic illustrated user guide
    QA-Report.md               QA audit, defect history and residual risks
    screenshots/raw/           raw UI captures used by README and generator
    screenshots/annotated/     generated numbered/arrow screenshots for the guide
  scripts/
    common.ps1                 shared SDK/cache discovery for the helper scripts
    start-from-source.ps1      run the app from source
    test.ps1                   run the xUnit suite
    publish.ps1                build the portable ZIP and checksum
    docs/                      guide template + screenshot/guide generator scripts
  src/IronManEnv/
    Program.cs                 single-instance bootstrap, error log, smoke modes
    Runtime/                   AppController, HotkeyManager, smoke runners
    Core/                      settings models, trigger matcher/validator, layout math
    Audio/                     NAudio capture, clap/speech detection, Whisper, TriggerService
    Workspace/                 display enumeration, command quoting, launch/window placement
    Persistence/               atomic local JSON settings store
    UI/                        WinForms pages, action dialog, visual LayoutCanvas
    IronManEnv.csproj
    app.manifest
  tests/IronManEnv.Tests/      xUnit tests mirroring the source modules
  .editorconfig                shared code style
  .gitattributes               consistent line endings / binary markers
  .gitignore                   build output, local caches and release staging
  CHANGELOG.md
  CONTRIBUTING.md
  LICENSE
  SECURITY.md
  dev-explanation.html          developer map of this structure
  IRON-Man-Env.sln
  README.md
```

`bin/`, `obj/`, `.tools/` and `dist/` are generated and ignored by Git; `dist\` holds release artifacts made by `scripts\publish.ps1`. The repository contains source once, under `src\`, and docs once, under `docs\`; copying docs or the README into a release ZIP is a packaging step, not another source copy.

Developer-only smoke modes of the executable:

```text
--smoke-test --data-dir <dir> --report <file>
--ui-smoke-test --data-dir <dir> --report <file> [--screenshot <png>] [--tab environments|quick|settings] [--sub-tab layout|actions] [--test-close]
--mic-smoke-test --report <file>
--model-smoke-test --model-dir <dir> --wav <16k-mono-16bit.wav> [--language auto|en|...] --report <file>
```

The smoke modes never register the global shortcut or save recorded audio. `--mic-smoke-test` opens the real default input for about two seconds and cancels it.

### Specialist agents used

This project was built by the lead with four project-specific subagents, all scoped to IRON-Man-Env only:

| Agent | Responsibility |
|---|---|
| `audio-trigger` | Audio capture, clap/speech detectors, local Whisper integration, trigger session lifecycle |
| `workspace-windows` | Display detection, command construction, app launching, window discovery and placement |
| `settings-ui` | WinForms UI, custom layout editor, and local settings persistence |
| `qa-review` | Core requirements tests, defect reports, requirements audit, residual-risk review |

---

## 11. Credits and next steps

### License

IRON-Man-Env is released under the **MIT License**. See [LICENSE](LICENSE) for the full terms.
You may use, modify, and distribute the project, including commercially, provided the copyright
notice and permission notice are retained.

### Third-party components

- **NAudio 2.2.1** — Windows audio capture
- **Whisper.net 1.9.1 / Whisper.net.Runtime** — local Whisper bindings
- **whisper.cpp multilingual `ggml-base.bin` model** — local speech recognition

Their upstream licenses apply.

### Candidate next steps

1. Real-device calibration: clap sensitivity, speech threshold, hotkey/tray/drag checks.
2. Real window-placement tests with your actual apps on the four-display layout.
3. Stable monitor identity (for example EDID/serial) instead of Windows `DISPLAYn` identifiers.
4. Per-window matching beyond executable name, and better handling for UWP/elevated windows.
5. Optional auto-start with Windows, import/export of settings, and further language testing.
