# Winlestia 2.0.0

Major release on top of 1.0.4. The installer is still unsigned: SmartScreen warns about an unknown publisher; choose "More info", then "Run anyway", and check the SHA-256 below.

## Upgrading from 1.0.x

- 1.0.4 has no built-in update. Download `WinlestiaSetup.exe` and run it over the existing install. Settings and data (`%LOCALAPPDATA%\Panneaux`) are kept.
- The Windows key now opens the search palette, fullscreen included. To get the Start menu back, choose "Nothing (Windows Start menu)" for the Windows key in Settings.
- Folders, ZIP archives and "Show in folder" open in Winlestia Files (on by default).
- A click on the dock clock opens the date and time panel, not the dashboard.

## New

- **Installer:** rebuilt `WinlestiaSetup.exe`: quick or custom install, update, repair, go back to an earlier version, uninstall. English, French, Spanish and Russian.
- **Installer safety:** Windows 11 64-bit (x64) is required and checked. A failed or cancelled update puts the previous version back. After an interruption while files are being replaced, the operation is finished or undone at the next sign-in if the setup file is still there; otherwise run a Winlestia setup again.
- **Silent install:** `/S` and `/D=`; exit codes are listed in [INSTALL.md](INSTALL.md).
- **Glass:** new material for panels, docks, menus and desktop cards, computed from the wallpaper. Four styles: Profond (default), Givré, Clair, Classique. Over a window, a panel shows the blurred wallpaper, not the window.
- **Winlestia Files:** rebuilt. Home page, several views, columns and grouping, folder tree, search with filters, preview and details panes, dual pane, tabs, multiple windows, batch rename, undo (it checks that this is the same file and refuses when in doubt), ZIP browsing and a settings window.
- **Phone link:** send and receive files with the LocalSend app (Android and iPhone). Off by default; every incoming transfer asks for confirmation. Comes with a Phone Winjet.
- **Music recognition:** button or Ctrl+Alt+M. Shazam by default, or AudD with your own key.
- **Date and time:** set the Windows clock from the dock. Windows asks for permission for each change, and names "Windows PowerShell".
- **Search and launcher:** typo tolerance, paths, `shell:` folders, web addresses, Windows commands, Ctrl+Shift+Enter to run as administrator.
- **Dock:** drop files on an app to open them with it; a thin zone at the end shows the desktop.
- **Updates:** Settings > General checks on click. While releases are unsigned, the button opens the official release page and downloads nothing.
- **Accessibility:** controls work from the keyboard, with a focus ring and screen reader names; the Windows "Animation effects" setting is followed.

## Fixes

- **Windows key:** the first press after unlocking could be ignored, and Windows plus a click or the wheel opened something on release. Both now behave as expected. If the interface does not respond, the key is left to Windows.
- **Closing a panel** left the keyboard nowhere. Focus now returns to the window you were in.
- **After a crash of the engine** the taskbar and icons could stay hidden. They are restored and Winlestia restarts (at most 3 times in 10 minutes). A frozen interface is detected and restarted too.
- **Desktop icons you had hidden yourself** were shown again. They now stay hidden.
- **Unreadable preferences file** was replaced by default settings. It is now left alone, and you are told when changes cannot be saved.
- **Lock screen:** if the interface closes while the session is locked, Windows now takes over, and the Winlestia lock stays until Windows confirms.
- **Clipboard:** text marked confidential by a password manager is no longer added to the history.
- **Copy and paste in Winlestia Files** no longer freezes the window when another program holds the clipboard.
- **New folder** in Winlestia Files always opens renaming.
- **Winjets:** the clock and agenda follow the Winlestia language.
- **Audio mixer** stopped working after the Windows audio service restarted. It now recovers.
- **Processor use at rest:** hidden or barely changing gauges kept animating and several services were polled in a loop. Winlestia now waits for Windows notifications.
- **Libraries:** System.Text.Json 10.0.16 and SQLite 3.53.3 (security fixes).

## Known issues

- The installer is not signed (SmartScreen, "unknown publisher").
- The installer was tested on a clean GitHub Windows runner: install, repair, update over a recreated 1.0.4 layout, uninstall. An update over a real 1.0.4 install, and resuming after a restart, have not been tested.
- Control Panel, MTP phones and devices, and the Open and Save dialogs stay with File Explorer.
- ZIP archives are read-only in Winlestia Files.
- Not checked with real hardware or input: right-button drag out of Winlestia Files, dragging tabs and between panes with the mouse, drive ejection, Quick Access, real network locations, a second screen, high contrast system colours.
- Going back to 1.0.x with settings written by 2.0 has not been tested.

## Install

Download `WinlestiaSetup.exe` below and run it. Updating from 1.0.x: run the new installer over the existing install.

SHA-256: `f382e9529df7b77a696009f9e6922e2b4e79017a91e0a946eb9de8e940f6f9cc`

Verify in PowerShell:

```powershell
Get-FileHash .\WinlestiaSetup.exe -Algorithm SHA256
```
