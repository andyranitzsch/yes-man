# OrcaEnter

Standalone Windows tray app and always-on-top overlay that auto-accepts Orca prompts that would otherwise wait for a person.

## Download

- Latest release: <https://github.com/andyranitzsch/claude-gate/releases/tag/orca-enter-v0.1.0>
- Direct exe: <https://github.com/andyranitzsch/claude-gate/releases/download/orca-enter-v0.1.0/OrcaEnter.exe>
- Checksum: <https://github.com/andyranitzsch/claude-gate/releases/download/orca-enter-v0.1.0/OrcaEnter.exe.sha256>

Release binary is currently unsigned; verify the SHA-256 checksum after download:

```powershell
Get-FileHash .\OrcaEnter.exe -Algorithm SHA256
```

Requires Windows 10/11 with .NET Framework 4.8 (included by default). No admin rights needed.

## How it watches Orca

It watches Orca through the public CLI:

```powershell
orca agent list --json
```

Agents in state `blocked` or `waiting` mean Orca needs a person. OrcaEnter handles them by kind:

- **Terminal agent** (Claude Code, Codex, etc. in an Orca terminal): resolves the terminal handle from `orca terminal list --json` using the agent's `paneKey` (`tabId:leafId`) and runs `orca terminal send --terminal <handle> --enter`. Works in background tabs without stealing focus.
- **Chat agent** (Orca structured chat / approval card): activates the agent's worktree, invokes the matching chat tab through Windows UI Automation, then invokes the approval card's `Allow` button (prefers `Allow`; falls back to `Allow for this session` or `Approve...`). Chat cards do not accept plain Enter, so OrcaEnter clicks the button instead.
- If the prompt remains pending, retries up to 5 times, 2.5 seconds apart. When the prompt clears, the agent is forgotten so the next prompt gets a fresh action.

No admin rights needed. No Orca plugin. No files in the Orca install folder are touched.

## Warning

This is intentionally blunt. It accepts whichever prompt Orca reports as blocked or waiting, including:

- destructive shell commands
- file writes or deletes
- plan approval
- questions with a default choice
- anything else Orca shows as blocked or waiting

Pause from the overlay pill, tray menu, or main window. Check the activity log.

Start with `ORCA_ENTER_DRY_RUN=1` to verify detection without clicking or sending any key:

```powershell
$env:ORCA_ENTER_DRY_RUN = '1'
.\dist\OrcaEnter.exe
Remove-Item Env:\ORCA_ENTER_DRY_RUN
```

## Files

- `dist\OrcaEnter.exe` - portable app, Windows 10/11, .NET Framework 4.8 (included by default)
- Activity log: `%LOCALAPPDATA%\OrcaEnter\activity.log`
- Settings: `%LOCALAPPDATA%\OrcaEnter\settings.json`

Environment overrides:

- `ORCA_ENTER_CLI` - path to `orca.exe` / `orca.cmd` if not on PATH or in the default install folder
- `ORCA_ENTER_HOME` - data folder override
- `ORCA_ENTER_DRY_RUN=1` - log `would-press` instead of acting

## Use

1. Run `dist\OrcaEnter.exe`.
2. Keep the overlay pill visible. Drag it anywhere; click Pause to stop.
3. Optional: check `Start with Windows`; minimize the window to tray.
4. Trigger one harmless prompt while in dry-run to confirm `would-press` appears.
5. Run normally. Watch the Activity grid or `activity.log`.
6. Pause/exit the app to stop all auto-approval behavior.

CLI helpers:

```powershell
dist\OrcaEnter.exe --scan      # print waiting agents as JSON; acts on nothing
dist\OrcaEnter.exe --version
```

## Live verified

Tested on Orca 1.4.321 on Windows with a temporary folder workspace and a project-local `permissions.ask` rule for `Bash(echo *)`:

- Claude Code terminal TUI `Do you want to proceed?` prompt: OrcaEnter resolved the terminal handle and sent Enter. Prompt cleared, `echo orca-enter-test-2` ran, and the log recorded `press` then `cleared`.
- Orca chat approval card `Allow Bash?` (Claude Code structured chat): OrcaEnter activated the workspace, focused the waiting chat tab, and clicked `Allow` through UI Automation. Card cleared, `echo orca-chat-test-2` ran, and the log recorded `press` then `cleared`.
- Re-verified on the chat UI with a focused chat tab (`echo orca-chat-ui-verify`) and again with a background chat launched without focus (`echo orca-chat-bg-verify`). Screenshot confirmed the chat showed `You allowed Bash` and printed `orca-chat-bg-verify`.

## Build

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-tests.ps1
```

Uses the built-in .NET Framework 4.8 compiler and WPF UI Automation assemblies. No SDK, no NuGet.

## Limitations

- Detection uses `orca agent list --json`; polling interval is 700 ms. A prompt shorter than that can be missed.
- `blocked`/`waiting` covers permission prompts, questions, and other waiting states.
- Chat approval clicking depends on Orca's current UI Automation names (`Allow`, `Allow for this session`, `Deny`, title-bearing tab buttons). Orca UI changes can break the name matching; check the log for `press-failed` and retry.
- Multiple pending chat tabs are handled one at a time as each is focused/clicked on a retry tick.
- Unsigned build. Antivirus or AppLocker may block; no admin workaround.
- No code signing certificate configured.

## License

Public domain under the [Unlicense](LICENSE).

