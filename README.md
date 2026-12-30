# ClaudeGate

A standalone Windows tray app that auto-approves selected Claude Code permission requests using Claude Code's native `PermissionRequest` hook. It does **not** click windows or send keystrokes.

## Contents

- **ClaudeGate** (this folder): policy-based auto-approval for Claude Code permission prompts via Claude Code's native `PermissionRequest` hook.
- **[OrcaEnter](orca-enter/)**: standalone Windows tray app and overlay that auto-accepts waiting Orca prompts (terminal Enter via terminal handle; chat approval cards via UI Automation).
  - Source: [`orca-enter/`](orca-enter/)
  - Release: <https://github.com/andyranitzsch/claude-gate/releases/tag/orca-enter-v0.1.0>

## Download

- Latest ClaudeGate release: <https://github.com/andyranitzsch/claude-gate/releases/latest>
- Direct exe: <https://github.com/andyranitzsch/claude-gate/releases/latest/download/ClaudeGate.exe>
- Checksum: <https://github.com/andyranitzsch/claude-gate/releases/latest/download/ClaudeGate.exe.sha256>

Release binaries are currently unsigned; verify the SHA-256 checksum after download:

```powershell
Get-FileHash .\ClaudeGate.exe -Algorithm SHA256
```

Requires Windows 10/11 with .NET Framework 4.8 (included by default). No admin rights needed.

## Why a hook and not a clicker

- Claude Code sends a `PermissionRequest` JSON payload to the hook when a tool is about to ask for permission.
- ClaudeGate returns an explicit `allow` decision only when a rule matches and every safety gate passes.
- The same mechanism works in a terminal, Orca terminal, or Orca chat, because the hook belongs to Claude Code, not to a terminal window.
- A screen-scraping clicker breaks when the UI changes and can approve the wrong dialog. This design never looks at the screen.

## Safety model

Default state after first launch: **auto-approve OFF**, **dry-run ON**, hook **not installed**.

ClaudeGate returns `allow` only when all of these are true:

1. The hook is installed and Claude Code is asking for permission (not another hook event).
2. `policy.json` has `enabled: true`.
3. `paused` is `false` and `dryRun` is `false`.
4. The tray app wrote a heartbeat in the last 20 seconds. If the tray app is closed, crashed, or killed, the hook falls back to Claude's normal prompt within 20 seconds.
5. The request passes the built-in guards and matches an enabled rule.

Fail-safe behavior:

- Any parse error, timeout, missing file, invalid regex, or exception produces **no stdout and exit code 0**, which leaves Claude's prompt in place. Errors are never treated as approval.
- Built-in never-allow tools: `AskUserQuestion`, `ExitPlanMode`, `EnterPlanMode`.
- Bash requests containing shell composition or substitution (`; & | > <` backtick `$ ( ) { }`, CR/LF) are never auto-approved. Only simple commands are eligible.
- Built-in Bash deny patterns always win over rules (for example `rm`, `del`, `sudo`, `git push`, `git reset`, `git clean`, `git checkout`, `curl`, `wget`, `npm publish`, `eval`, `exec`, `iex`, `Remove-Item`, `reg delete`).
- File tools are limited to the session `cwd`. Paths outside it are rejected. Reparse points/junctions inside the path are rejected.
- Built-in file deny paths: `.env*`, `.git/`, `.ssh/`, `*.pem`, `*.key`, `*.pfx`, `*.p12`, `id_rsa`, `id_ed25519`, credentials files, `.npmrc`, `.netrc`. Writes/edits under `.claude/` and `.orca/` are also denied.
- A Claude deny rule still wins over a hook allow (Claude Code behavior). A hook allow cannot override a deny rule.

## Rules

Rules live in `%LOCALAPPDATA%\ClaudeGate\policy.json` and are edited in the tray window.

A rule has:

- `enabled`: on/off
- `tool`: exact tool name, or pipe-separated names (`Read|Edit|Write`)
- `pattern`: .NET regex tested against the rule subject
- `note`: free text

Rule subjects:

| Tool | Subject |
| --- | --- |
| `Bash` | Full trimmed command, simple commands only |
| `Read`, `Write`, `Edit`, `MultiEdit`, `NotebookEdit` | Workspace-relative path with `/` separators |
| Other tools (for example MCP tools) | Compact JSON of `tool_input` |

Default rules, shipped disabled at the master-switch level:

- `git-read`: `^git (status|diff|log|branch|show|rev-parse)(\s|$)` on `Bash`
- `npm-check`: `^npm (test|run lint|run build|run typecheck)(\s|$)` on `Bash`
- `workspace-files`: `^.+$` on `Read|Edit|Write` (still subject to built-in deny paths and workspace boundary)

## Files

Stored in `%LOCALAPPDATA%\ClaudeGate\`:

- `policy.json` - master switches and rules
- `audit.jsonl` - rotating local decision log (5 MB x 2); includes the matched subject truncated to 500 characters
- `heartbeat` - updated every 3 seconds while the tray app runs; deleted on clean exit

Claude settings edited on install:

- `%USERPROFILE%\.claude\settings.json`
- Backup: `settings.json.claudegate.bak`
- Only the hook entry whose `command` points at `ClaudeGate.exe` is added or removed. Existing hooks are preserved.
- Install path in settings is the path of the running exe. Build/run the app from its final folder before installing the hook.

## Usage

1. Run `dist\ClaudeGate.exe`. The tray window opens.
2. Optional: check **Start with Windows**.
3. Click **Install hook**. Back up Claude settings first (done automatically).
4. Keep **Dry-run** checked and **Enable auto-approve** unchecked at first. Use Claude Code normally and inspect the **Activity** tab.
5. When the matched requests look right, turn off **Dry-run** and check **Enable auto-approve**.
6. Use **Paused** or tray menu -> Pause as a kill switch. Closing the tray window also stops approvals after the heartbeat expires.

CLI helpers:

```powershell
dist\ClaudeGate.exe install
dist\ClaudeGate.exe uninstall
dist\ClaudeGate.exe status
dist\ClaudeGate.exe hook   # used by Claude Code; reads hook JSON on stdin
```

## Build

No SDK or NuGet packages are required. Uses the built-in .NET Framework 4.8 compiler.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

Output: `dist\ClaudeGate.exe`.

The exe carries version info (product `ClaudeGate`, version `0.2.0`), an embedded app icon, and a manifest with `asInvoker` (no elevation), per-monitor DPI awareness, and Windows 10/11 compatibility.

## Signing

No trusted code-signing certificate is present on the development machine by default, so the shipped exe is unsigned until signed with your certificate. A self-signed certificate does not satisfy SmartScreen or antivirus reputation and can look more suspicious; do not distribute a self-signed build.

Use a publicly trusted code-signing certificate (OV or EV from a CA, or Azure Trusted Signing). Import it into `Cert:\CurrentUser\My` with its private key, then:

```powershell
# Certificate in Cert:\CurrentUser\My
.\build.ps1 -Thumbprint <SHA1-THUMBPRINT>

# PFX file; keep the password out of shell history
$env:CLAUDE_GATE_PFX_PASSWORD = '<password>'
.\build.ps1 -PfxPath C:\secure\codesign.pfx
Remove-Item Env:\CLAUDE_GATE_PFX_PASSWORD
```

The build signs with SHA-256 and an RFC 3161 timestamp (`http://timestamp.digicert.com` by default, override with `-TimestampServer`), then verifies with `Get-AuthenticodeSignature`. A signature is only useful on target PCs when the certificate chains to a trusted root and has code-signing EKU. OV certificates build SmartScreen reputation over time; EV certificates get immediate reputation.

After signing, check:

```powershell
Get-AuthenticodeSignature .\dist\ClaudeGate.exe | Format-List Status, SignerCertificate
```

Expect `Status : Valid` on a machine that trusts the issuer. Also submit the signed exe to Panda's false-positive form if Panda still flags it, and to Microsoft Security Intelligence if Defender flags it.

## Limitations and open items

- Hook allow decisions in Orca structured chat need an end-to-end live test. Claude Code docs say `PermissionRequest` hooks run alongside the SDK `canUseTool` host and whichever decides first applies.
- Bash matching is deliberately conservative: compound commands, pipes, redirects, and substitutions are left for Claude's prompt.
- The audit log stores command text locally. Do not enable rules on commands that contain secrets you do not want written to `audit.jsonl`.
- Release builds are unsigned until a trusted code-signing certificate is configured. Windows SmartScreen and some antivirus products may warn or block on first run.
- No literal UI clicker. If a prompt comes from something other than Claude Code's `PermissionRequest` event (for example an Orca-specific dialog that does not go through Claude Code hooks), this app will not answer it.

## License

This is free and unencumbered software released into the public domain under the [Unlicense](LICENSE).
