# Security policy

## Supported versions

Security fixes are applied to the latest public release. The current release line is **0.1.x**.

## Reporting a vulnerability

Please do **not** open a public issue for a security problem. Once the repository is published,
use GitHub's **Private vulnerability reporting** (Security → Report a vulnerability) for the
repository. If that is not available, contact the repository owner privately through the channel
listed on the published repository profile.

Include:

- the affected version and Windows build;
- a short description of the impact;
- minimal reproduction steps or a proof of concept;
- whether the issue requires a malicious configuration, local access, or only a wrongly
  recognised voice/clap trigger.

Do not attach real recordings, API keys, passwords, personal configuration files or other
sensitive data. Approval decisions and model downloads are intentional local actions; free
speech is never converted directly to shell commands by an AI.

## Scope

IRON-Man-Env is a local Windows desktop application. It intentionally executes actions the user
configured (applications, scripts, commands). A user's deliberate script is not a vulnerability
by itself. In scope are, for example:

- microphone capture starting outside an armed session or failing to stop;
- audio being written to disk or sent to a network service unexpectedly;
- a trigger selecting a different configured target than the validated mapping;
- bypassing trigger uniqueness/validation or loading settings that cause unsafe unexpected
  behaviour outside what the user configured;
- argument/path handling that turns a user-configured target into a different unintended execution.

## Privacy reminder

The app processes audio in memory, keeps the microphone closed while idle, and uses the network
only when the user explicitly requests the local Whisper model download. Keep these properties
in every change.

