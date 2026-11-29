# Winlestia 1.0.3

Feature and fix release on top of 1.0.2. The installer is still unsigned: SmartScreen shows a warning; choose "More info", then "Run anyway", and check the SHA-256 below.

## New

- **Interface scale:** the interface scales in proportion to the main screen's resolution (panels, lock screen and guided tour included). It is 1.0 on a 2560 x 1440 reference and kept between 0.5 and 2.0.
- **Static bar:** with "Hide the taskbar" unchecked in Settings > Docks and panels, the dock becomes a full-width bar that reserves the bottom edge of the screen. In fullscreen it becomes the floating dock again.
- **Dock size:** 75 to 150 %. **Favourites size:** 32 to 72 px. The panel stays visible and updates live while you adjust.
- **Shortcut recorder:** shows conflicts with other actions and accepts multi-key chords.
- **Dock:** stable app order (order of appearance, independent of focus); the standard Windows notification area can be shown in the dock (off by default); jump lists in app menus.
- **Workspaces:** programs you launch, portable ones included, are added to your workspace. The list stays on this PC.
- **Bookmarks and links:** browser detection, with logos in Settings.
- **Top panel:** optional tab switching on hover and closing when the pointer leaves it. In fullscreen it opens after a 0.5 s hold on the top edge.
- **Media pill:** can be dragged to any of the four screen edges.
- **Winjets:** the edit grid is fixed and centred on the work area.
- **Apps:** installs, updates and removals of MSIX packages are picked up as they happen.

## Changes

- Start-up caches and a warm render pass (`WINLESTIA_NO_WARMRENDER=1` turns it off; `WINLESTIA_PROFILE_STARTUP=1` profiles start-up in `frontend.log`).
- Lock screen: settings layout reworked.

## Fixes

- Winjets: cards invisible after Win+D or after leaving edit mode.
- Screen-edge reservation lost when Explorer resets the work area.
- Panels closing while you were typing, clicking or dragging.
- Windows key in fullscreen: the native Start menu is closed and the dock is revealed instead.
- Lock screen: binding loop in `LockNotifs`.
- Lock screen: layout of the settings buttons.

## Install

Download `WinlestiaSetup.exe` below and run it. Updating from 1.0.2: run the new installer over the existing install.

SHA-256: `7111b304b54bf16677b007c08d126cc9ead34c0dcc595e2f3acdc80191dea0d7`

Verify in PowerShell:

```powershell
Get-FileHash .\WinlestiaSetup.exe -Algorithm SHA256
```
