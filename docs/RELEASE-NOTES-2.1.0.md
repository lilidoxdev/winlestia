# Winlestia 2.1.0

Released on 2026-12-26. The installer is still unsigned: SmartScreen warns about an unknown publisher; choose "More info", then "Run anyway", and check the SHA-256 below.

## Upgrading

- From 2.0.0 or 1.0.x: download `WinlestiaSetup.exe` and run it over the existing install. Settings and data are kept.
- Alt+Tab now opens the Winlestia switcher. To get the Windows one back, turn off "Winlestia Alt+Tab" in Settings > Shortcuts.

## New

- **Settings:** rebuilt. A home page and twelve pages, with previews drawn from your wallpaper and less text. Rare options are under "Advanced".
- **Dock editor:** shows the bar, the drawer and the hidden buttons; drag a button to move it.
- **Alt+Tab:** Winlestia replaces the Windows switcher. The selected window is shown large over the blurred wallpaper, with a strip of all windows below. Same keys: Shift+Tab, arrows, Del, Esc, Ctrl+Alt+Tab. On by default; turn it off in Settings > Shortcuts.
- **Guided tour:** rebuilt. You make the real gesture on the real panel, and the tour recognises it.
- **AI companions:** each AI app found on the PC (Codex, Claude, OpenCode, Antigravity, Cursor, Copilot, Grok) gets a pixel character behind the open dock and a robot on the wallpaper. Hovering shows the state of the app and, for Codex and Claude, what is left of the 5-hour and weekly quotas. The robot tells you when a task is done or a question is waiting. Settings > AI turns it off or selects the apps.

## Fixed

- Small screens and high display scales: panels, settings and widgets use the available space.
- Dock menu > stop an app: the confirmation replaces the menu, and confirmation dialogs have an opaque background.

## What the companions read

Local logs and counters written by the AI apps on this PC. No credentials are read and nothing is sent.

| App | State | Quotas |
| --- | --- | --- |
| Codex | yes | 5 hours and week |
| Claude | yes | 5 hours and week, as of the app's last reading |
| OpenCode | yes, from local activity | no percentage: replies and tokens for today and the last 7 days |
| Antigravity, Cursor | yes, from local activity | not available |
| Copilot, Grok | presence only | not available |

## Known limits

- Alt+Tab lists the windows of the current virtual desktop only. Windows keeps its own switcher in fullscreen, in front of an elevated window and with AltGr.
- Not checked with real hardware: Alt+Tab across several screens with different scales, and a physical small screen (small sizes were tested in simulation).
- For some permission requests, the AI apps leave no local trace, so no alert is shown.

## Install

Download `WinlestiaSetup.exe` from the [2.1.0 release](https://github.com/lilidoxdev/winlestia/releases/tag/v2.1.0) and run it.

SHA-256: `592f77b07124a91d6e8662f891905ee516b52fcd4db5672bbe03e76b13915a50`

Verify in PowerShell:

```powershell
Get-FileHash .\WinlestiaSetup.exe -Algorithm SHA256
```
