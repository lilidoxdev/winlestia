<div align="center">

<img src="docs/media/banner.webp" alt="Winlestia: a port of Caelestia for Windows 11" width="100%">

# Winlestia

**A free, open-source desktop shell for Windows 11, with colours derived from your wallpaper.**

<a href="https://discord.gg/5jXv7NRj3Q"><img src="https://img.shields.io/badge/Join%20our%20Discord-5865F2?style=for-the-badge&logo=discord&logoColor=white" alt="Join the Winlestia Discord server" height="40"></a>

[![Release](https://img.shields.io/github/v/release/lilidoxdev/winlestia?style=flat-square)](https://github.com/lilidoxdev/winlestia/releases/latest)
[![License](https://img.shields.io/github/license/lilidoxdev/winlestia?style=flat-square)](LICENSE)
[![Windows 11](https://img.shields.io/badge/Windows-11-0078D4?style=flat-square)](docs/INSTALL.md)

[Download WinlestiaSetup.exe](https://github.com/lilidoxdev/winlestia/releases/latest) · [2.1.0 release notes](docs/RELEASE-NOTES-2.1.0.md) · [Install guide](docs/INSTALL.md) · [Shortcuts](docs/SHORTCUTS.md) · [Troubleshooting](docs/TROUBLESHOOTING.md) · [Discord](https://discord.gg/5jXv7NRj3Q)

</div>

Winlestia replaces the surface of Windows 11 (taskbar, panels, launcher), not the system. The taskbar is swapped for a dock, and a dashboard,
glass panels and desktop widgets (Winjets) sit on top of your normal desktop. Your files, windows and wallpaper stay where they are.

It is a port of [Caelestia](https://github.com/caelestia-dots/shell), its visual reference. The interface uses Qt Quick, and a .NET 8 service
handles the Windows side. The current version is 2.1.0.

<img src="docs/illustrations/v2-desktop.webp" alt="Winlestia desktop with the dashboard open, the dock, the bookmark rail and the social rail" width="100%">

## Colour follows your wallpaper

With the **Automatic** theme, the colours of the panels are derived from the current wallpaper. Change the wallpaper and the shell is recoloured.
A fresh install uses the **Porcelain** theme (light, warm), which is fixed and does not follow the wallpaper. To switch, open Settings
(Customize), then Appearance, then Theme, and select **Automatic**. The Automatic theme starts with a glass transparency of 5 %, adjustable in
Settings. The glass is computed from your wallpaper, in four styles: Deep (default), Frosted, Light and Classic. Panels placed over a window show
the blurred wallpaper, not the window behind them. Classic uses the blur provided by Windows.

<img src="docs/illustrations/v2-palette.webp" alt="The dashboard on three wallpapers (aurora, teal, warm): the interface colours follow each one" width="100%">

The optional terminal integration applies the same palette to Command Prompt (see the Terminal entry in [More](#more)).

## AI companions

New in 2.1: each AI app found on the PC (Codex, Claude, OpenCode, Antigravity, Cursor, Copilot, Grok) gets a small pixel character peeking over the open dock.
Click it to bring it out, click again to open the app. Hover it to see what the app is doing and, for Codex and Claude, what is left of the 5-hour and weekly quotas. Its robot lives on the wallpaper (it reads, skates, chats with the others, takes a balloon or a boat), sits on the edge of any Winjet you drop it on, and leans in from the left edge of the screen to
tell you when a task is done or a question is waiting. Everything is read from local files; turn it off in Settings > AI.

## Demo

<img src="docs/media/demo-preview.webp" alt="Winlestia demo: desktop, Winjets, wallpaper switcher, other wallpapers and lock screen" width="100%">

The interface images on this page show the real Winlestia interface and the real Winlestia Files, rendered with demonstration data; the wallpaper
and the blur are recomposed (see [docs/illustrations](docs/illustrations/README.md)).

## What is new in 2.1

- **Settings**: rebuilt, with a home page, twelve pages and previews drawn from your wallpaper.
- **Alt+Tab**: Winlestia's own window switcher, with a large preview of the selected window.
- **Dock editor** by drag and drop, and a **guided tour** where you make the real gestures.
- **AI companions** for the AI apps found on the PC.
- **Small screens** and high display scales: panels, settings and widgets use the available space.

Details: [release notes](docs/RELEASE-NOTES-2.1.0.md).

## What is new in 2.0

- **Glass**: a new material for panels, docks, menus and desktop cards, computed from the wallpaper. Four styles in Settings > Appearance: Profond (default), Givré, Clair and Classique.
- **Windows key**: on its own it now opens the search palette, fullscreen included. Settings offers other targets, or leaves the key to Windows.
- **Search**: tolerates typos in app names, opens typed paths, `shell:` folders and web addresses, runs Windows commands like Win+R.
- **Winlestia Files**: rebuilt, with a home page, several views, filters, preview and details panes, dual pane, batch rename, undo and read-only ZIP browsing. It also takes over ZIP archives and "Show in folder".
- **Phone link** (LocalSend, off by default) and **music recognition** (Ctrl+Alt+M).
- **Clock**: a click on the dock clock sets the Windows date and time (one Windows permission prompt per change).
- **Accessibility and power use**: keyboard control and screen reader names for controls; far fewer timers and polls at rest.
- **Updates**: Settings > System checks for a new version when you click, and opens the official release page.

Full list: [CHANGELOG.md](CHANGELOG.md) (in French) and [2.0.0 release notes](docs/RELEASE-NOTES-2.0.0.md). Earlier versions: [1.0.4](docs/RELEASE-NOTES-1.0.4.md), [1.0.3](docs/RELEASE-NOTES-1.0.3.md), [1.0](docs/RELEASE-NOTES-1.0.md).

## Feature tour

### Dock

A dock instead of the Windows taskbar, with window previews on hover and a virtual-desktop indicator. It grows with the open apps and scrolls
with the mouse wheel when it overflows. It auto-hides: it slides away about 0.45 s after the pointer leaves it, and appears when the pointer
reaches the bottom edge of the screen. A click on the clock opens the date and time panel.

With "Hide the taskbar" unchecked, the dock is a static full-width bar that reserves the bottom edge of the screen (it becomes the floating dock in fullscreen). The dock size (75 to 150 %) is set in Settings > Dock, with a live preview. Open apps keep a stable order, jump lists appear in app menus, and the Windows notification area is always in the dock. Files dropped on an app open with it.

<img src="docs/illustrations/v2-dock.webp" alt="The Winlestia dock with pinned apps, running indicators and status icons" width="100%">

<img src="docs/illustrations/v2-dock-menu.webp" alt="An app menu on the dock with recent items, tasks, pin and window actions" width="65%">

Optional battery indicator for connected Bluetooth and XInput devices (headset, gamepad, mouse, keyboard), next to the clock: one icon, gauge
and percentage per device, in the error colour at 20 % or less. Hovering shows the name and state, clicking opens the Controls panel.
Settings > Dock turns it off and chooses which paired devices appear, and their type.

### Control center and social rail

The Control center has toggle tiles (Wi-Fi, Bluetooth, Dark theme, Light mode), volume and per-display brightness sliders (DDC/CI, external
displays too) and capture/clipboard shortcuts. Wi-Fi, Bluetooth and Sound sub-pages open inside the panel: Wi-Fi network list, Bluetooth device
connect/disconnect, output/input device selection and per-application volume. The right-edge social rail gathers notifications from Discord,
Instagram, Snapchat, WhatsApp, Telegram and Gmail. A left-edge rail shows your browser bookmarks.

<img src="docs/illustrations/v2-control-center.webp" alt="Control center with Wi-Fi, Bluetooth, theme, volume and brightness controls" width="60%">

### Winjets

Small desktop widgets placed behind your windows, drawn with the liquid glass v2 treatment. The ten built-in Winjets are Calendar, Clock, Music,
System, Markets, Storage, Files, Notes, Agenda and Weather, plus Battery and Phone. Editing and custom Winjets:
see [Winjets: editing and custom packages](#winjets-editing-and-custom-packages).

<img src="docs/illustrations/v2-winjets.webp" alt="Weather, calendar, processor, storage and notes Winjets on the desktop" width="100%">

### Personalization and settings

Settings has a home page and twelve pages: Appearance, Dock, Panels, AI, Desktop and Winjets, Windows, Shortcuts, Sound and media, Notifications,
Phone, Lock, System. Options come with a preview drawn from the wallpaper; the rarely used ones are under "Advanced". The search field opens the
right page and highlights the row.

<img src="docs/illustrations/v2-settings-glass.webp" alt="Appearance page of the settings with theme, material, transparency, size and animations" width="70%">

<img src="docs/illustrations/v2-glass-styles.webp" alt="The control center in the four glass styles: Light, Frosted, Deep and Classic" width="70%">

- **Dock** and **Panels**: the dock, the bookmarks panel (left edge) and the social networks panel (right edge) can each be hidden. Hiding the dock
  while it replaces the Windows taskbar gives the Windows taskbar back, so there is always one bar.
- **Shortcuts**: every global shortcut in one page, grouped. "Modifier" opens a recorder that accepts multi-key chords; a combination reserved by Windows or
  already used by another action is refused with the reason (the conflicting action is named). Fixed shortcuts (backup dashboard shortcut, desktop rescue, tiling keys, dictation
  key) show why they cannot be changed here. A shortcut that another application already holds at start-up is flagged "Inactif".
- **Browser and favourites** (Panels): detected browsers are listed with their logos; the favourites size (32 to 72 px) shows a live preview.
- **Top panel** (Panels): it can switch tab on hover and close when the pointer leaves it. In fullscreen it opens after a 0.5 s hold on the top edge.
- **Opening Settings**: **Win+Alt+S** (reassignable), the tray icon menu ("Paramètres de Winlestia"), or `winlestia panel settings` from a terminal.
- Also in Settings: screen frame, accent border on windows, desktop logo, quiet mode (dock and OSD hidden during fullscreen), on-screen
  indicators for volume, brightness and microphone, and optional automatic tiling (off by default; Ctrl+Alt+arrows).

### Phone link

Off by default. Phone link uses the LocalSend app (Android and iPhone) on the same local network. Every incoming transfer asks for confirmation, and received files are marked as coming from the Internet.

<img src="docs/illustrations/v2-link.webp" alt="Winlestia Link asking to accept two files from Alex's phone" width="45%">

### Lock screen

Press **Ctrl+Alt+L**.

<img src="docs/illustrations/v2-lock-screen.webp" alt="Lock screen with clock, weather, system readings and media controls" width="100%">

### Window overview

Press **Win+Alt+Tab** (Win+Alt+V if Windows refuses it).

### Alt+Tab

Winlestia replaces the Windows Alt+Tab with its own switcher, with live thumbnails. The keys are the same; see [Shortcuts](docs/SHORTCUTS.md#alttab). The option "Winlestia Alt+Tab" on the Shortcuts page of Settings turns it off.

<img src="docs/illustrations/v2-alttab.webp" alt="Alt+Tab: the selected window shown large, with a strip of all windows below" width="100%">

### Push-to-talk dictation

Hold **AltGr** to dictate. Off by default.

### Winlestia Files

The redesigned file manager: the shell's glass, folder icons in your palette colour, a home page, several views with columns and grouping, a folder tree, search with filters and subfolders, preview and details panes, dual pane, tabs and multiple windows, batch rename, undo and its own settings window. ZIP archives open like folders, read-only. Folders sort apart from files unless you turn on "Mix folders and files".

By default it replaces File Explorer for folders, ZIP archives and "Show in folder" (another program you associated with `.zip` keeps it). Control Panel, MTP phones and devices, and the Open and Save dialogs stay with Windows. The emergency rescue (even without .NET) and `--restore-taskbar` hand folders back to Explorer; you then have to turn the option on again in Settings.

<table>
<tr>
<td width="50%" valign="top">

<img src="docs/illustrations/v2-files-preview.webp" alt="Winlestia Files in the dark theme with the preview pane" width="100%">

</td>
<td width="50%" valign="top">

<img src="docs/illustrations/v2-files-light.webp" alt="Winlestia Files in the light theme, details view" width="100%">

</td>
</tr>
<tr>
<td width="50%" valign="top">

<img src="docs/illustrations/v2-files-dual-pane.webp" alt="Winlestia Files with two folders side by side" width="100%">

</td>
<td width="50%" valign="top">

<img src="docs/illustrations/v2-files-menu.webp" alt="Winlestia Files context menu with its sort submenu" width="100%">

</td>
</tr>
</table>

### Dashboard

Press **Ctrl+F1**. The dashboard has four pages: **Dashboard** (clock, calendar, weather, media), **Media**, **Performance** and **Workspaces**.

<img src="docs/illustrations/v2-dashboard.webp" alt="Dashboard with weather, calendar, system gauges and media player" width="80%">

- Media: the track playing in Windows, with audio bars that run only while the panel is visible. Nothing is recorded.
- Music recognition: the button next to the media controls (or **Ctrl+Alt+M**) listens to the PC's audio output for about ten seconds and shows the title, artist, cover and links to Shazam, YouTube and Spotify, plus the last few tracks found. Settings → Media and audio → Music recognition turns it off, switches to AudD with your own API key, or clears the history.
- Performance: CPU, GPU, memory and storage readings.
- Workspaces: your applications, games, projects and documents, with search.

### More

<table>
<tr>
<td width="50%" valign="top">

**Workspaces**

<img src="docs/illustrations/v2-workspaces.webp" alt="Workspaces page of the dashboard" width="100%">

Applications, Games, Projects and Documents boards, your favorites, recent shortcuts and quick actions (Clipboard, Quick command, Add website,
Customize). Programs you launch, portable ones included, are added to the workspace.

</td>
<td width="50%" valign="top">

**Your space**

<img src="docs/illustrations/v2-your-space.webp" alt="Your space: applications grouped by favorites, recent and category" width="100%">

Applications grouped by favorites, recent and category, with search.

</td>
</tr>
<tr>
<td width="50%" valign="top">

**Media**

<img src="docs/illustrations/v2-media.webp" alt="Media panel" width="100%">

The track playing in Windows, in the dashboard and in the Control center.

</td>
<td width="50%" valign="top">

**Performance**

<img src="docs/illustrations/v2-performance.webp" alt="Performance panel" width="100%">

CPU, GPU, memory and storage readings.

</td>
</tr>
<tr>
<td width="50%" valign="top">

**Tools**

<img src="docs/illustrations/v2-tools.webp" alt="Tools panel" width="100%">

Screen capture with annotation (**Ctrl+F3**), text recognition (OCR) on a captured area, colour picker, pixel ruler, clipboard history, focus
timer, notes, pin a window on top (**Ctrl+F8**), a large-files view, and a recycle-bin / clipboard / zip drop zone that appears when you drag a
file toward the top of the screen.

</td>
<td width="50%" valign="top">

**Wallpaper switcher**

<img src="docs/illustrations/v2-wallpaper-switcher.webp" alt="Wallpaper switcher" width="100%">

**Win+Alt+W** opens a full-screen wallpaper switcher with live preview and per-display targeting.

</td>
</tr>
<tr>
<td width="50%" valign="top">

**Command palette**

<img src="docs/illustrations/v2-search.webp" alt="Quick command listing the applications and commands that match cal" width="100%">

**Ctrl+F2** (or the Windows key) opens the palette: calculator, `>emoji`, `>wallpaper`, `>file ` for indexed files, open windows, Windows Settings pages and session
actions (each asks for confirmation).

</td>
<td width="50%" valign="top">

**Terminal**

Opt-in at setup: Command Prompt through [Clink](https://github.com/chrisant996/clink), with colours synchronized to the wallpaper palette.
Reversible. Clink is downloaded at install time, so this option needs an Internet connection.

**Panels**

Messenger and bookmark side rails, and a `winlestia` command line to script the running shell.

</td>
</tr>
</table>

## Install

Requires **Windows 11 (64-bit)**. No administrator rights needed.

1. Download `WinlestiaSetup.exe` from the [GitHub Releases page](https://github.com/lilidoxdev/winlestia/releases/latest).
2. Check it: run `Get-FileHash .\WinlestiaSetup.exe -Algorithm SHA256` in PowerShell and compare the result with the SHA-256 printed in the release notes.
3. Run it. The installer is **not code-signed**, so SmartScreen warns about an unknown publisher: choose **More info**, then **Run anyway**.

<img src="docs/media/installer/en-01-welcome.webp" alt="WinlestiaSetup welcome screen: Install, Quick install or Customise" width="60%">

<table>
<tr>
<td width="50%" valign="top">

<img src="docs/media/installer/en-07-appearance.webp" alt="WinlestiaSetup Appearance screen: theme and glass style" width="100%">

</td>
<td width="50%" valign="top">

<img src="docs/media/installer/en-08-desktop.webp" alt="WinlestiaSetup Desktop screen: what Winlestia shows and what it replaces" width="100%">

</td>
</tr>
</table>

After installing, move the pointer to the bottom edge of the screen to reveal the dock. Full guide and options: [docs/INSTALL.md](docs/INSTALL.md).

### Update from 1.0.x

1.0.4 and earlier have no built-in update: download the 2.1.0 installer and run it over the existing install. It closes the running shell, moves the previous program folders to a backup and keeps your settings (`%LOCALAPPDATA%\Panneaux`). The Windows key then opens the search palette instead of the Start menu; change this in Settings if you prefer.

### Go back to 1.0.x

Uninstall (keep your settings), then run the installer from the [1.0.4 release](https://github.com/lilidoxdev/winlestia/releases/tag/v1.0.4). Going back with settings written by 2.0 has not been tested.

### Uninstall

Run `WinlestiaSetup.exe` again and choose uninstall, or use Settings > Apps > Installed apps > Winlestia, or the "Désinstaller Winlestia" entry of the power menu. The Windows taskbar is restored first. You choose whether settings and data (`%LOCALAPPDATA%\Panneaux`) are kept or sent to the Recycle Bin.

### Restore the Windows taskbar

If the taskbar is missing: press **Ctrl+Alt+Backspace**, or run `Winlestia.exe --restore-taskbar` from the `Glass-v5` folder of the install. This also hands folders back to File Explorer. Ctrl+Alt+Backspace stops the shell and restores the desktop icons; the taskbar comes back with it. More options: [docs/RESTORE.md](docs/RESTORE.md) (in French).

## Usage

| Shortcut | Action |
|---|---|
| Windows key | Search palette (changeable) |
| Ctrl+F1 | Dashboard |
| Ctrl+F2 | Command palette |
| Ctrl+F3 | Screen capture |
| Ctrl+F8 | Pin window on top |
| Win+Alt+W | Wallpaper switcher (Ctrl+Alt+W if Windows refuses it) |
| Win+Alt+Tab | Window overview (Win+Alt+V if Windows refuses it) |
| Ctrl+Alt+L | Lock screen |
| Ctrl+Alt+M | Recognise the music playing |
| Ctrl+Alt+Backspace | Emergency rescue |

All shortcuts (reassignable in Settings), palette prefixes and the `winlestia` command: [docs/SHORTCUTS.md](docs/SHORTCUTS.md).

## FAQ

**The Windows taskbar is missing.** Wait a few seconds (a watchdog restores it), press Ctrl+Alt+Backspace, use the Start menu shortcut "Restaurer la barre des tâches Windows", or run `Winlestia.exe --restore-taskbar` or `RETABLIR_BARRE_WINDOWS.exe` in the `Glass-v5` folder of the install. See [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md).

**Does it replace File Explorer?** Only for folders, ZIP archives and "Show in folder". Control Panel, MTP phones and devices, and the Open and Save dialogs stay with Windows. You can turn this off in Settings.

**Why does the update button only open a web page?** The releases are not signed, and Winlestia refuses to launch an unsigned installer it downloaded. Download it yourself and check the SHA-256.

**Why does Windows warn me about the installer?** The installer and the programs it installs are not code-signed, so SmartScreen cannot show a publisher. Verify the SHA-256, then use "More info", "Run anyway". A matching checksum shows the file is the published one; it does not replace a signature.

**Where are my settings and logs?** In `%LOCALAPPDATA%\Panneaux`. The name is the project's former name, kept on purpose. Uninstalling keeps this folder; see Privacy and data below to remove it.

**Why "Panneaux" in some file names?** Same reason: legacy name.

## Winjets: editing and custom packages

Winjets are small desktop widgets placed behind your windows, on the desktop. Each one is a package (a ZIP or a folder) that describes its layout, settings and data in JSON; no code from a package is ever run. The default set is: Calendar, Clock, Music (the Windows media session), System, Markets (Yahoo Finance equities and indexes), Storage, Files, Notes, Agenda (an ICS link, for example an Outlook published calendar) and Weather (a city setting, or the Windows location), plus Battery. They follow your palette and sit on the glass; see [all of them](docs/media/winjets/all.png). Add them from Settings > Winjets. Each Winjet has its own background transparency slider (0 to 100 %, or "Par défaut" to follow the global glass setting), under the settings button of its row; text stays opaque.

To move or resize Winjets, double-click one: edit mode starts for all of them (double-click again, Esc, or a click on the empty desktop ends it). A grid of cells (168 px with a 16 px gap, so 4 x 2 cells is 720 x 352) appears under the cards with the screen centre lines. Drag a card by its body or a handle; edges and sizes snap to the grid, to the screen centre and to the other cards, with an accent guide line when they align. Hold Alt for free placement. The grid is centred on the screen's work area. The position is saved once, when you release.

To make your own, see [docs/winjets/MON-PREMIER-WINJET.md](docs/winjets/MON-PREMIER-WINJET.md) (step-by-step guide, in French) and the format reference [docs/winjets/FORMAT-v1.md](docs/winjets/FORMAT-v1.md). A fill-in template and an example are in `docs/winjets/`.

## Known limitations

- The installer and programs are unsigned: SmartScreen shows "unknown publisher".
- Control Panel, MTP phones and devices, and the Open and Save dialogs stay with File Explorer.
- ZIP archives are read-only in Winlestia Files: extract files to change them.
- The shell panels are translated into English, Spanish and Russian; some rarer labels derived from the system may still appear in French. The language is chosen automatically from the Windows display language. To force it, set the `language` key (`auto`, `fr`, `en`, `es` or `ru`) in `%LOCALAPPDATA%\Panneaux\Caelestia\language.json`. Fallback text is French.
- Not tested on a clean machine or virtual machine, and not tested after a real reboot or sign-in (the start-up scheduled task was launched manually).
- Windows 11 x64 only.
- Temperature is shown in Celsius only.
- The optional terminal integration prints a welcome banner in French, with your session and computer names.
- When you confirm a wallpaper in the switcher, the previous one can flash briefly before the new one appears.

## Tests

`dotnet test tests/Winlestia.Tests --filter "Category!=Desktop"` and `pytest -q`, or `tools/test-all.ps1` for both. Details in [docs/TESTS.md](docs/TESTS.md).

## Privacy and data

- Update check: only when you click; it asks `api.github.com` for the latest release.
- Phone link: off by default; when on, it talks to devices on your local network.
- Lyrics are looked up on lrclib.net, and the Markets Winjet reads Yahoo Finance.
- The social rail opens the websites of those services inside Winlestia. Clipboard history is on by default and can be turned off.
- Weather: when no city is set, your approximate location is found from your IP address through wttr.in (which therefore sees your IP address); the forecast comes from Open-Meteo. Set a city to avoid the IP lookup. Temperature is in °C only.
- Music recognition: capture starts only when you press the button or the shortcut and stops after about ten seconds; the audio is never written to disk. With Shazam (default), only an audio fingerprint is sent, using the unofficial endpoint that the ShazamIO library uses, so it may stop working without notice. With AudD, a 16 kHz clip is sent to api.audd.io with your key, which is stored encrypted with Windows DPAPI. The history (`music-history.json` in the data folder) keeps titles, artists and links only.
- Start-up: the installer writes a Run value named `Panneaux` under `HKCU`. On the first shell start it is migrated to a per-user scheduled task, `WinlestiaShell`, and the Run value is removed.
- After uninstalling, the registry value `HKCU\Software\Winlestia\DisplayName` and the profile folder `%LOCALAPPDATA%\Panneaux` are kept so a later update can reuse them. To remove them, delete the folder and run `Remove-Item -Path HKCU:\Software\Winlestia -Recurse` in PowerShell.

## Roadmap

**Shipped in 2.0:** new glass, rebuilt file manager, phone link, music recognition, date and time panel.

**Shipped in 1.0:** dynamic dock, redesigned Control center, ten built-in Winjets, lock screen, window overview, push-to-talk dictation, WPF installer. See [CHANGELOG.md](CHANGELOG.md).

**Shipped in 0.9.2:** redesigned settings in eight pages with search, palette editor, terminal that follows the light or dark theme, keyboard shortcuts page with rebinding, redesigned file manager, dock icons for packaged apps, separately hideable dock, bookmarks and social panel.

**Shipped in 0.9.0:** Wi-Fi panel, per-display brightness, dashboard audio bars, fullscreen quiet mode, full-screen wallpaper switcher, richer command palette, settings search, tiling shortcuts, `winlestia` command line. See [CHANGELOG.md](CHANGELOG.md).

**Ideas, not promises:** support for enterprise and hidden Wi-Fi networks, more testing on other display layouts, and a code-signed installer.

## Contributing

Issues and pull requests are welcome; see [CONTRIBUTING.md](CONTRIBUTING.md). Report security problems privately: [SECURITY.md](SECURITY.md).

## Licence and credits

Winlestia is released under the [GNU GPL v3.0](LICENSE). It is a port of and is inspired by [Caelestia](https://github.com/caelestia-dots/shell) by caelestia-dots and contributors (GPL-3.0). The optional terminal integration uses [Clink](https://github.com/chrisant996/clink) (GPL-3.0), fetched at install time. Qt/PySide6, .NET, NAudio, LibreHardwareMonitor and other components, are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

**Bundled wallpapers.** The 10 images in `assets/wallpapers` were supplied by the maintainer and are shipped as unmodified original files. They are **not** covered by the GPL-3.0 licence: rights remain with their owners and their licence has not been established. See [assets/wallpapers/CREDITS.txt](assets/wallpapers/CREDITS.txt). A rights holder can ask for an image to be removed by opening a [GitHub issue](https://github.com/lilidoxdev/winlestia/issues).
