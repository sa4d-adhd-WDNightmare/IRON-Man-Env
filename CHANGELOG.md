# Changelog

All notable changes to IRON-Man-Env are recorded here. This project follows a human-readable
version history; semantic versioning will be used for public releases.

## [Unreleased]

### Planned

- Real-device calibration pass for clap sensitivity, speech thresholds, hotkey and tray behaviour.
- Integration tests against real application windows on multiple physical displays.
- Stable display identity (EDID/serial) instead of Windows `DISPLAYn` identifiers.
- Per-window matching beyond executable name; improved UWP/elevated-window handling.
- Optional start with Windows, settings import/export, and more language testing.

## [0.1.0] — 2026-12-28

First working MVP.

### Added

- Private, shortcut-armed Windows tray application (`Ctrl+Alt+Space` default, configurable).
- One-shot local speech recognition with the multilingual Whisper `ggml-base.bin` model.
- Configurable hand-clap trigger: any count from 1 to 20 can be assigned to an environment.
- Unlimited user-created environments with editable name, voice phrases, clap count, notes and
  missing-display behaviour.
- Actions: Application, File, Folder, URL, PowerShell script, Batch script, inline PowerShell
  command, and Comment.
- Per-application choice between `LaunchNew` and `ReuseExisting`.
- Visual multi-monitor Layout editor: drag, resize, numeric percentages, display selector,
  normal/maximised/minimised state and portrait/flipped-display support.
- `CancelIfMissing` and `LaunchAvailable` environment behaviour.
- Quick Targets for opening one program directly by voice.
- Local JSON persistence, atomic saves, and recovery/backup of malformed settings files.
- Per-action confirmation before execution and hidden-window option for script actions.
- Local microphone only while armed; audio processed in memory and never written to disk.
- Arabic illustrated HTML user guide, annotated screenshots, developer guide and QA report.
- Automated test suite: **625 passed, 0 failed, 0 skipped**.
- Released under the MIT License (see `LICENSE`).

### Verified

- Release build: 0 warnings, 0 errors.
- Portable build detects four displays, including one portrait display rotated 270°.
- Bundled model transcribes test speech locally; real default microphone opens and releases
  correctly during a short smoke check.
- The application starts and its five settings pages render; closing the window hides it to the tray.

### Known limitations

See [README.md](README.md#known-limits) and [docs/QA-Report.md](docs/QA-Report.md). The main gaps at
this version are real-device end-to-end trigger testing and moving real application windows on
multiple monitors.
