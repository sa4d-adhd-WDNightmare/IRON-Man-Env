# IRON-Man-Env

**A private, shortcut-armed voice and clap launcher for Windows.**  
Create your own environments, assign each one voice phrases and/or a clap count, lay out its windows across your real monitors, and let IRON-Man-Env prepare everything when you ask.

Version **0.1.0** — first working MVP, built to be developed further with you.

> The app ships **empty**: there is no preset "Bug Bounty" environment, phrase, clap count, or layout. The screenshots below use a temporary demo configuration that exists only for UI testing.

## Set up and start — step by step

### Option A — use the ready portable build (recommended)

No installer, no .NET installation, no Python, no database, and no internet connection are needed.

**1. Extract the ZIP completely.**

Extract `IRON-Man-Env-0.1.0-win-x64.zip` (or use the already-extracted `dist\IRON-Man-Env-win-x64\` folder). Keep the folder contents together, especially `IRON-Man-Env.exe`, its DLL/runtime files, and `models\ggml-base.bin`. Do not run the executable from inside the ZIP preview.

**2. Allow microphone access in Windows.**

Open **Windows Settings → Privacy & security → Microphone**, enable microphone access, and enable **Let desktop apps access your microphone**. The app opens the default input device only after you press its shortcut or **Listen Now**.

**3. Start the application.**

Double-click:

```
IRON-Man-Env.exe
```

The first window opens on the **Settings** tab and a tray icon appears in the notification area. Nothing is listening yet. The header should show **Speech model: ready** and the number of detected displays (four on this machine).

- If Windows SmartScreen appears because the ZIP came from the internet, choose **Run anyway** only if you trust where you got this build.
- If a startup notice says the shortcut is already used by another program, choose another combination on the Settings page and click **Save**.
- Closing the window with **X** hides it in the tray; it does not exit. Reopen it from the tray icon. To stop it completely, right-click the tray icon and choose **Exit**.

**4. Create your first environment.**

1. Open **Environments → Add**.
2. Give it a name, type your voice phrases (one per line), tick **Enable clap trigger** and choose a count if you want claps, then choose the missing-display behavior.
3. Open the **Actions** sub-tab inside that environment and choose **Add**. Pick an action kind (for example **Application**), browse to the program path, set arguments if needed, and choose **LaunchNew** or **ReuseExisting** for an application. Tick **Include in layout** if you want to position its window.
4. Open the **Layout** sub-tab, select the environment and window, choose its display, then drag/resize the blue rectangle or edit **X %, Y %, Width %, Height %** and **Window state**.
5. Click **Save**. You can return later and edit the name, phrases, clap count, actions, or layout at any time.

**5. Test it.**

Right-click the tray icon and choose **Listen Now** (or press `Ctrl + Alt + Space` while the app is running). The header changes to **Listening**. Say one of your configured phrases, or make no speech and clap your configured number of times. The target environment/quick target starts and the app returns to **Idle — mic off**.

If the app does not hear the speech clearly, check the language option, the speech end-silence value, and the microphone level. If claps are missed or false-triggered, adjust **Clap sensitivity**, clap delay, and minimum gap in **Settings**.

**6. Know where your setup is stored.**

- Your environments and settings: `%LOCALAPPDATA%\IRON-Man-Env\settings.json` (created when you first click **Save**).
- Local model bundled with the portable build: `<extracted folder>\models\ggml-base.bin`.
- If you want a separate settings profile, set the environment variable `IRON_MAN_ENV_DATA_DIR` before starting the app.
- To reset the app, exit from the tray, then move or delete `%LOCALAPPDATA%\IRON-Man-Env\settings.json`. The portable folder itself can be moved anywhere; keep its files together. Uninstalling is simply exiting the app and deleting the extracted folder (plus the data folder if you want to remove your saved settings).

### Option B — set up and start from source (for development)

For running the source code instead of the ready build:

1. Install **.NET 8 SDK (x64)** from <https://dotnet.microsoft.com/download/dotnet/8.0>. Only the portable build skips this requirement.
2. Open PowerShell in the project root (`IRON-Man-Env`, the folder containing `IRON-Man-Env.sln`).
3. Check the SDK, restore, then run the app:

```powershell
dotnet --version
dotnet restore IRON-Man-Env.sln
dotnet run --project src\IronManEnv\IronManEnv.csproj -c Release
```

The first source run does not include the bundled model automatically. Open **Settings**, press **Download / prepare local model**, and wait for the 148 MB multilingual model to download once to `%LOCALAPPDATA%\IRON-Man-Env\models\ggml-base.bin`. This is the only operation in the app that uses the network. After that, stop and start the app with the same `dotnet run` command whenever you want.

In **this prepared workspace**, the SDK lives inside the workspace rather than on the system `PATH`. The helper script below sets the needed paths and starts the source build for you (run from the project root with Windows PowerShell):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\start-from-source.ps1
```

The helper uses `..\.tools\dotnet\dotnet.exe` when present, or a system-installed `dotnet` otherwise. When it uses the workspace-local SDK, it keeps the source-run settings under `.tools\source-run-data` so the prepared workspace stays self-contained.

### Using it day to day

The package includes the .NET 8 runtime and the local multilingual **Whisper base** speech model, so voice recognition works offline immediately. On first launch the app is idle in the tray and opens on the **Settings** page. Nothing is listening to the microphone.

- **Default global shortcut:** `Ctrl + Alt + Space` (change it in Settings).
- **Arm:** press the shortcut, or choose **Listen Now** from the tray menu. The header changes to Listening and the microphone is opened only for this one-shot session.
- **Voice:** say a phrase configured for an environment or quick target. Example (only if you configure it): “start bug bounty”.
- **Claps:** with no speech, clap the count assigned to an environment. Example (only if you configure it): two claps. Counts 1–20 are allowed and each count can belong to only one environment.
- **After a match:** the microphone is already closed for claps; for voice it closes when your utterance ends, before local transcription. The matching environment or program is then launched.
- **Cancel:** press the shortcut again while armed, or use **Cancel Listening** in the tray. With no command, the session ends at the configured timeout.

### بدء سريع بالعربية

1. **فُكّ ضغط الحزمة كاملة** في مجلد عادي، مع إبقاء كل الملفات معًا، وخصوصًا `IRON-Man-Env.exe` ومجلد `models` ومجلد `runtimes`. لا تحتاج تثبيتًا ولا اتصالًا بالإنترنت؛ النموذج الصوتي مضمّن.
2. **اسمح للميكروفون:** من إعدادات Windows اختر «الخصوصية والأمان ← الميكروفون»، وفعّل الوصول إلى الميكروفون واسمح لتطبيقات سطح المكتب باستخدامه.
3. **شغّل التطبيق** بالنقر المزدوج على `IRON-Man-Env.exe`. تظهر النافذة أولًا على تبويب **Settings**، ويظهر رمز التطبيق بجوار الساعة. لا شيء يستمع إلى الميكروفون في هذه الحالة. يجب أن يظهر **Speech model: ready** وعدد الشاشات المكتشفة (أربع شاشات لديك).
4. **أنشئ أول بيئة:** من **Environments** اضغط **Add**، واكتب الاسم، ثم عبارة صوتية أو أكثر (كل عبارة في سطر). فعّل **Enable clap trigger** واختر عدد التصفيقات إن أردت. احفظ أو أكمل أولًا.
5. **أضف الإجراءات:** داخل البيئة افتح تبويب **Actions** ثم **Add**. اختر النوع (مثل **Application**)، وحدد مسار البرنامج، وأدخل الوسائط إن وجدت. اختر **LaunchNew** لفتح نسخة جديدة أو **ReuseExisting** لاستخدام نافذة مفتوحة. فعّل **Include in layout** إن أردت وضع النافذة في تصميم الشاشات.
6. **صمّم الـ Layout:** افتح تبويب **Layout**، اختر البيئة والنافذة، ثم اسحب المستطيل لتغيير مكانه أو اسحب زاويته لتغيير حجمه، أو أدخل قيم X/Y/Width/Height بالنسبة المئوية. اختر الشاشة والحالة. اضغط **Save**.
7. **جرّب:** من أيقونة النظام اختر **Listen Now** (أو اضغط `Ctrl + Alt + Space`). سيظهر **Listening**. قل عبارتك، أو اصمت وصفّق العدد الذي اخترته. بعد نجاح الأمر يعود التطبيق إلى **Idle — mic off**.
8. **للإغلاق الكامل:** من أيقونة النظام اختر **Exit**. زر X في النافذة يخفيها في منطقة الإشعارات فقط.
9. **مكان الإعدادات:** بعد أول ضغط على **Save** تُحفظ في `%LOCALAPPDATA%\IRON-Man-Env\settings.json`. الميكروفون مغلق دائمًا أثناء الخمول، ولا تُسجَّل الأصوات على القرص، وتحويل الكلام إلى نص يتم محليًا بعد إغلاق الميكروفون.

للتشغيل من الكود المصدري بدلًا من النسخة الجاهزة: ثبّت **.NET 8 SDK** ثم نفّذ من مجلد المشروع:

```powershell
dotnet restore IRON-Man-Env.sln
dotnet run --project src\IronManEnv\IronManEnv.csproj -c Release
```

وعند أول تشغيل من المصدر اضغط **Download / prepare local model** في تبويب Settings لتنزيل النموذج المحلي مرة واحدة. في مساحة العمل هذه يمكنك بدلًا من ذلك تشغيل:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\start-from-source.ps1
```

## What you can customize

### Environments

- Add as many environments as you want; duplicate, rename, edit, or delete them at any time.
- For each environment choose:
  - **name**;
  - **voice phrases** — one or more editable lines; English, Arabic, and mixed phrases are normalized for case, punctuation, spacing, and Arabic diacritics;
  - **clap trigger** — optional checkbox, with an editable count from 1 to 20;
  - **missing-display behavior**;
  - **notes**.
- The same voice phrase or clap count cannot be assigned to two environments/quick targets. The app tells you what conflicts before saving.

### Actions inside an environment

Add any number of actions, reorder them with Up/Down, enable/disable each one, and edit them whenever you like.

| Action kind | What it opens/runs |
|---|---|
| Application | An `.exe` path with optional arguments. Supports window placement and reuse-existing behavior. |
| File | A file using its Windows file association. |
| Folder | A folder in File Explorer. |
| URL | An `http://` or `https://` address in the default browser. |
| PowerShell script | A `.ps1` file via `powershell.exe -NoProfile -ExecutionPolicy Bypass -File`, with optional arguments and working folder. |
| Batch script | A `.cmd`/`.bat` file via `cmd.exe /d /s /c`, with optional arguments and working folder. |
| Command | A complete inline Windows PowerShell 5.1 command in the Target field. Arguments are not used for this kind. |
| Comment | A named reminder/no-op step. |

For script/command actions you can choose **Run hidden**, **Working folder**, and **Confirm before run**. The app runs actions with your current Windows privileges; it does not silently elevate to administrator.

For **Application** actions choose what happens if the program is already open:

- **LaunchNew** — always start a new instance/window.
- **ReuseExisting** — find an existing visible window for that executable and move it into your layout instead of launching a duplicate.

Reuse is matched per executable/process, not per document. See [Known limits](#known-limits-and-what-is-not-verified-yet).

### Visual multi-monitor layout

- The app detects the actual connected displays each time it runs and shows them in the Layout editor with their real relative positions, work areas, scaling, and rotation.
- Give an Application action a placement (Add to layout / **Include in layout** in the action dialog), then in the **Layout** tab:
  - drag the window between displays or within a display;
  - drag its bottom-right handle to resize;
  - or edit **X %, Y %, Width %, Height %** and **Window state** (`Normal`, `Maximized`, `Minimized`) numerically.
- Positions are stored as fractions of the target display's usable work area, so they survive resolution/scaling changes on that screen.
- Every rectangle is kept inside its display. A portrait (including flipped portrait) monitor is drawn as portrait and receives normal physical pixel coordinates.

Detected on this machine during the build:

| Display | Orientation | Work area | Rotation |
|---|---|---|---|
| Primary laptop output (`\\.\DISPLAY1`) | Landscape | 1920 × 1020 | 0° |
| `\\.\DISPLAY2` | Landscape | 1920 × 1032 | 0° |
| `\\.\DISPLAY6` | **Portrait (flipped)** | 1080 × 1872 | 270° |
| `\\.\DISPLAY7` | Landscape | 1920 × 1032 | 0° |

Display numbers are assigned by Windows; the app labels screens by real geometry and rotation. It does not choose any layout for you.

### Missing displays

For each environment choose one behavior:

- **CancelIfMissing** (default) — before launching anything, check that every display used by the layout is connected. If one is missing, open nothing and report which action/display needs attention.
- **LaunchAvailable** — launch everything that does not need the missing display, skip positioned windows that do, and report what was skipped.

### Quick Targets

Quick targets open one program directly by voice without a layout. Each has a name, executable path, optional arguments/working folder, and one or more editable voice phrases. Example: phrases “open brave browser” / “open brave” → your Brave `.exe` path.

### Trigger settings

All values are editable in the Settings tab:

| Setting | Default |
|---|---:|
| Global shortcut | `Ctrl+Alt+Space` |
| Listening timeout | 8000 ms |
| Clap finish delay (quiet time after claps) | 650 ms |
| Minimum gap between separate claps | 170 ms |
| Clap sensitivity | 0.60 (0.05–1.00) |
| Speech end silence | 800 ms |
| Minimum speech duration | 180 ms |
| Whisper language | `auto` (use `en`, `ar`, or another Whisper code to force one) |
| Model override | empty (uses bundled `models\ggml-base.bin`, or `<data>\models\ggml-base.bin` if you download to app data) |

The Settings page also has **Refresh displays** and **Download / prepare local model** for a custom data directory without a bundled model. The app never downloads a model automatically.

## Privacy and safety

- **No always-on microphone.** Idle/tray mode keeps no capture object open. The microphone is opened only by the global shortcut or tray **Listen Now**, for one bounded session.
- **One-shot sessions.** After a match, cancelled session, timeout, or error, capture is stopped and the state returns to Idle.
- **Local and memory-only speech.** Captured PCM is processed in memory, put into an in-memory WAV image for Whisper.net, transcribed locally, and never written to disk by IRON-Man-Env.
- **No cloud speech service.** The only network operation is the optional, explicit Whisper model download in Settings. The portable build here already includes the model.
- **Configured commands only.** A transcript or clap count only selects an environment/quick target you configured. Free speech is never converted into arbitrary shell commands by an AI. You can, however, deliberately configure arbitrary PowerShell/batch/command actions yourself.
- **Confirmation option.** Any action can require a Yes/No confirmation (default answer No); this is per action.
- **Local settings.** Saved as `%LOCALAPPDATA%\IRON-Man-Env\settings.json`. The app logs only unhandled exception details to `<data>\logs\errors.log`; it does not log transcripts or audio.

## Screenshots

All screenshots use an isolated, test-only demo configuration, so only the screenshots contain the example environment.

![Environments editor](docs/screenshots/environments.png)

![Actions editor](docs/screenshots/actions.png)

![Layout editor with four displays](docs/screenshots/layout.png)

![Quick Targets editor](docs/screenshots/quick-targets.png)

![Settings](docs/screenshots/settings.png)

## Verification completed

These checks were run against the final source/build in this workspace:

| Check | Result |
|---|---|
| Solution build (Release publish) | **0 warnings, 0 errors** |
| Full automated test suite | **625 passed, 0 failed, 0 skipped** |
| Headless packaged smoke test (`--smoke-test`) | `ok=true`; empty defaults; 0 validation errors; **4 displays**, **1 portrait** (rot 270°, 1080×1872) |
| Bundled model readiness in portable build | `speechModelReady=true` |
| Real local Whisper transcription on synthesized 16 kHz speech | “Start bug bounty.”, “Open Brave Browser.”, “Open Calculator.” — exact transcripts, ~2.5–4.3 s on CPU |
| Real default microphone check (`--mic-smoke-test`) | Input opened for ~2 s, state Listening; cancelled; state Idle; no capture errors |
| Real UI rendering (in-process `MainForm`/`DrawToBitmap`, isolated data) | All five pages rendered; closing the window hid it to tray and the process stayed alive |
| Published `.exe` live start (isolated data dir) | Main window opened; process stayed responsive; no startup error |

### Known limits and what is not verified yet

This is an MVP; expect to calibrate it with real use and improve it together.

- **Not yet exercised with real clapping/speaking through a physical microphone end-to-end.** Detector math and pipeline transitions are unit-tested on synthetic audio; real mic open/release is verified; real Whisper transcription is verified separately with synthesized speech. Clap sensitivity and speech thresholds may need tuning for your room and microphone.
- **Not yet exercised on real app windows across all four displays.** Display enumeration, layout math, quoting, launch planning, window discovery, reuse/move logic and placement requests are tested with fakes/unit tests, but no real app window was moved onto the Philips portrait screen during automated verification. UWP windows, elevated apps, launchers that hand off to another process, or apps that enforce minimum sizes may not be positioned as expected.
- **Real mouse drag/resize gestures and real hotkey keypresses were not UI-automated here.** Geometry and hit logic have unit tests and the UI is rendered; actual mouse dragging, tray clicks, and shortcut delivery through Windows should be the first manual smoke checks.
- **Latin accents are not folded in phrase matching** (Arabic harakat/tatweel/alef variants are folded). Use alternate phrases if needed.
- **Display IDs come from Windows** (`\\.\DISPLAYn`). Reconnecting/rearranging monitors may change the number; a saved placement may then report that display as missing. Use **Refresh displays** and re-assign if that happens.
- **ReuseExisting is per executable**, not per document or arguments: two Notepad actions with different files still match the same Notepad process and will pick an existing Notepad window. Use LaunchNew where per-document windows matter.
- **Command actions run in Windows PowerShell 5.1**, not PowerShell 7 or `cmd`. `&&` is not a valid separator there; use `;` or a script file.
- **Window rectangles use Windows outer window bounds**; the visible content can be slightly smaller because of borders.
- No auto-start-with-Windows toggle, import/export, or dark native controls yet. These are good candidates for the next iteration.

## Build, test, and publish from source

Prerequisites: Windows 10/11 x64 and .NET 8 SDK.

```powershell
dotnet restore IRON-Man-Env.sln
dotnet build IRON-Man-Env.sln -c Release
dotnet test tests\IronManEnv.Tests\IronManEnv.Tests.csproj -c Release

# Self-contained portable folder:
dotnet publish src\IronManEnv\IronManEnv.csproj -c Release -r win-x64 --self-contained true -o dist\IRON-Man-Env-win-x64
```

In this prepared workspace the SDK is not on `PATH`. Use the helper with Windows PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\test-core.ps1 -Filter "FullyQualifiedName~IronManEnv.Tests."
```

Regression test map and limitations review: [docs/QA-Report.md](docs/QA-Report.md).

### Project layout

```
src/IronManEnv/
  Program.cs                 single-instance bootstrap, global exception log, smoke modes
  App/                       AppController, HotkeyManager, smoke runners (namespace IronManEnv.Runtime)
  Core/                      settings models, trigger matcher/validator, layout math
  Audio/                     NAudio capture, speech/clap detectors, Whisper model, TriggerService
  Workspace/                 display enumeration, command quoting, launch/window placement runner
  Persistence/               atomic local JSON SettingsStore
  UI/                        WinForms MainForm pages, action dialog, visual LayoutCanvas
tests/IronManEnv.Tests/      xUnit tests (Core, Audio, Workspace, UI geometry, Persistence, Runtime)
tools/                       workspace-local dotnet helper
scripts/                     QA test runners
docs/                        QA report and screenshots
dist/IRON-Man-Env-win-x64/   self-contained runnable build (includes model)
```

The specialist agents that built this project with the lead were `audio-trigger`, `workspace-windows`, `settings-ui`, and `qa-review`; all were scoped to IRON-Man-Env only.

## Third-party components

NAudio 2.2.1 (audio capture), Whisper.net 1.9.1 / Whisper.net.Runtime (local Whisper bindings), and the whisper.cpp multilingual `ggml-base.bin` model. Their upstream licenses apply.

## Next iteration candidates

1. Real-device calibration pass: clap sensitivity, speech threshold, real hotkey/tray/drag checks.
2. Real window placement tests with the actual Brave/proxy/terminal apps on the four-display layout.
3. Stable monitor identity (EDID/serial) instead of `DISPLAYn`.
4. Per-window matching beyond executable name; app-specific placement hints for UWP/elevated windows.
5. Auto-start option, profile import/export, optional Arabic-first UI, more language testing.
