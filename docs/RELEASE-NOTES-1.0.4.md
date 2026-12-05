# Winlestia 1.0.4

Feature and fix release on top of 1.0.3. The installer is still unsigned: SmartScreen shows a warning; choose "More info", then "Run anyway", and check the SHA-256 below.

## Upgrading from 1.0.x

- The executable is now `Winlestia.exe` (it was `Panneaux.Glass.exe`). The scheduled task and the Start menu shortcut are updated by the installer; the previous `Glass-v5` folder is backed up.
- Restore the Windows taskbar with `Winlestia.exe --restore-taskbar`. The recovery tool (Ctrl+Alt+Backspace) and the restore scripts recognise both names.
- The command-line tool moved to `Glass-v5\cli\winlestia.exe`. The `winlestia` command is unchanged and the PATH entry points to `\cli`.
- The install folder is still `Glass-v5` and the data folders are still named `Panneaux`, so settings and data carry over.

## New

- **Rename:** `Winlestia.exe`, a new icon for the app, the installer and the shortcuts. Task Manager shows "Winlestia" and Qt window titles start with "Winlestia ·".
- **Dock:** reworked animations. Left click brings to front, minimises or launches; middle click opens a new instance; Shift + right click opens the window's system menu. An app asking for attention blinks three times, then stays in the tertiary colour. "Run as administrator" only shows for apps that allow it. Pins are matched by path and arguments, and by AUMID.
- **Background apps pill:** three mini icons, a "+N" counter and a chevron. It opens a horizontal panel above the bar; the dock stays visible while it is open. A cross on hover stops an app after a confirmation (not offered for system processes, Explorer, Windows Security, Winlestia or Python).
- **Reordering:** the bar icons (Wi-Fi, volume, settings, power...) and the pill can be dragged to reorder; the order is saved.
- **Notification area:** always on; the setting is removed.
- **Notifications rail (right edge):** Discord, Instagram, Snapchat, WhatsApp, Telegram and Gmail with an unread counter per icon, a history drawer (open, remove, clear all), reordering by long press or vertical drag, and a right-click menu (open an extra window, close all windows, hide the icon).
- **Bookmarks rail (left edge):** open a bookmark, choose the browser, hide a bookmark, show all again, delete in the browser after confirmation.
- **Screen capture (Ctrl+F3):** rebuilt editor. Pick a window or an area, then annotate the frozen screen with select, rectangle, ellipse, line, arrow, pen, highlighter, text, numbered step, pixelate, spotlight and crop. Per-gesture undo history; export is rendered in physical pixels. Copy to clipboard (verified), PNG, pin, OCR.
- **Installer:** "Create a desktop shortcut" option (fr, en, es, de), ticked by default. The choice is kept on update; from 1.0.x it is only ticked if a shortcut existed. Uninstall removes it.
- **Files:** the file explorer is localised in English, French, Spanish and Russian.

## Fixes

- Notification area: no duplicate icons, every icon is clickable (protocol v4, re-registration on `TaskbarCreated`). Fixes the Windows 25H2 report on 1.0.3.
- Capture no longer stays stuck in modal mode after the native window has disappeared.
- Menu coordinates correct with mixed DPI.
- No more small placeholder icons in a grid in the bar.
- An app's right-click menu in the notification area no longer disappears.
- Pill drag: swaps at the real middle of the neighbouring icon.
- Icon pointing to a missing PNG: atomic write, deferred deletion after 30 s, one reload, then a neutral icon.
- The dock no longer steals the foreground; no timer runs while it is hidden.
- WhatsApp, Snapchat and other windows fit the work area; the bottom is no longer cut off.
- Notification rail drag: starts immediately and the icon no longer snaps back offset.

## Known issues

- Not checked on a real desktop: stopping an app with the cross, how the drag feels, Esc during the confirmation.
- Notification rail: counters freeze during a drag; the Snapchat tooltip can stay after release.
- Installing over a renamed 1.0.3 build has not been confirmed on screen.

## Install

Download `WinlestiaSetup.exe` below and run it. Updating from 1.0.x: run the new installer over the existing install.

SHA-256: `0013BFA4FB4FA0BD7F9A52776C7C85FAD794593608040B01A8544E8E0A40D65C`

Verify in PowerShell:

```powershell
Get-FileHash .\WinlestiaSetup.exe -Algorithm SHA256
```
