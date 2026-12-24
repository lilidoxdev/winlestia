# Installing Winlestia

This guide is for people who just want Winlestia running, with no technical background required.

## What you need

- Windows 11, 64-bit (x64). The setup refuses to install, update or repair on anything older than Windows 11 (build 22000) or on a non-x64 system such as ARM64; uninstalling stays possible.
- Nothing else to install. The setup brings its own runtimes.
- About a minute. No administrator rights are needed: Winlestia is installed for your user account only, in `%LOCALAPPDATA%\Programs\Winlestia`.
- An Internet connection only if you tick the optional terminal integration (see below).

## 1. Download

Go to the [Releases page](https://github.com/lilidoxdev/winlestia/releases/latest) and download `WinlestiaSetup.exe`, the installer (version 2.0.0). Its SHA-256 is printed in the [v2.0.0 release notes](https://github.com/lilidoxdev/winlestia/releases/tag/v2.0.0) once the release is published.

## 2. Verify the download (recommended)

The installer is not code-signed (see the next section). A checksum lets you confirm the file you received is the one that was published and was not altered or truncated.

1. Open PowerShell (Start menu, type `PowerShell`).
2. Run, adjusting the folder if you did not save to Downloads:

   ```powershell
   Get-FileHash "$env:USERPROFILE\Downloads\WinlestiaSetup.exe" -Algorithm SHA256
   ```

3. Compare the `Hash` shown by PowerShell with the SHA-256 in the [release notes](https://github.com/lilidoxdev/winlestia/releases/tag/v2.0.0). It must match exactly (letter case does not matter).

If the values differ, do not run the file. Download it again, and open an issue if it still differs.

## 3. SmartScreen will probably warn you

The Winlestia binaries are **not signed** with a code-signing certificate. Windows SmartScreen therefore shows "Windows protected your PC" for a file it has not seen widely. This is expected, and it does not by itself mean the file is harmful. It does mean Windows cannot tell you who published it, which is why the checksum step above matters.

If the checksum matched and you want to continue:

1. Click **More info**.
2. Click **Run anyway**.

## 4. Run the setup

`WinlestiaSetup.exe` is a single window. It is available in English, French, Spanish and Russian; pick the language on the welcome screen. It installs for your account only, without administrator rights, and nothing is written until you confirm on the summary screen.

<img src="media/installer/en-01-welcome.webp" alt="WinlestiaSetup welcome screen" width="60%">

### First installation

The welcome screen offers three paths:

| Choice | Screens |
|---|---|
| **Install** | Location, Appearance, Summary |
| **Quick install** | Default settings, then the Summary |
| **Customise** | Location, Appearance, Desktop, System, Summary |

- **Location**: the installation folder (by default `%LOCALAPPDATA%\Programs\Winlestia`), with the required and free disk space. About 100 MB must also be free where `%TEMP%` lives. Your settings and data stay in `%LOCALAPPDATA%`, whatever folder you pick.
- **Appearance**: theme (Automatic, Porcelaine, Nuit) and glass style (Light, Frosted, Deep, Classic; glass applies with the Automatic theme), with a preview that uses your wallpaper.
- **Desktop**: switches for the Winlestia bar (hides the Windows taskbar), Dock, Pill, Social rail, Bookmarks rail and Files instead of File Explorer.
- **System**: Start with Windows, Desktop shortcut, Start menu entries, Command on the PATH, Terminal colours (off by default; needs Internet for Clink) and an optional nickname.
- **Summary**: lists what will happen, with a link to the licence (GPL-3.0, nothing to accept). Confirming starts the installation, followed by the final screen.

<img src="media/installer/en-07-appearance.webp" alt="Appearance screen" width="49%"> <img src="media/installer/en-08-desktop.webp" alt="Desktop screen" width="49%">

### When Winlestia is already installed

The welcome screen shows the installed version and its folder, and offers:

- **Update** (older version installed): replaces the program and keeps your settings.
- **Repair** (same or older version installed): copies the program files again and recreates the shortcuts.
- **Go back** (newer version installed): installs the version of this setup instead. The older version may ignore recent settings.
- **Uninstall**: removes Winlestia and restores Windows; you choose what happens to your data.

The current version is backed up and put back if an update fails or is cancelled. If Windows stops while the files are being replaced, the setup finishes or undoes the operation at your next logon, as long as the setup file is still there; otherwise run any Winlestia setup again. If an emergency restore of File Explorer happened before, an update or repair does not turn Files back on unless you switch "Files instead of File Explorer" yourself.

## 5. First launch

When Winlestia starts, the Windows taskbar is replaced by the Winlestia dock (this can be turned off in Settings). A few things to try:

- Move the pointer to the **bottom edge of the screen** to reveal the dock. The dock auto-hides: it slides away about half a second after the pointer leaves it. The Windows key opens the Winlestia search palette; in Settings you can choose another target, or "Nothing (Windows Start menu)" to leave the key to Windows. If you uncheck "Hide the taskbar" in Settings > Docks and panels, the dock becomes a static full-width bar that reserves the bottom edge; the dock size (75 to 150 %) is set on the same page.
- The default theme is dark and fixed; it does not follow the wallpaper. The **Automatic** theme does: open Settings (Customize), then Appearance, then Theme, and select **Automatic**.
- **Ctrl+F2** opens the command palette.
- **Ctrl+F1** opens the dashboard.
- The full list is in [SHORTCUTS.md](SHORTCUTS.md).

If something looks wrong, jump to [TROUBLESHOOTING.md](TROUBLESHOOTING.md). The most important thing to know: **Ctrl+Alt+Backspace** is an emergency exit, and the Start menu has a "Restore the Windows taskbar" shortcut.

## Updating from an older version

Version 1.0.4 and earlier have no built-in update: download the installer from the Releases page. Run the new `WinlestiaSetup.exe`. The setup detects the existing install and offers to update, repair or uninstall. It closes the running shell itself before replacing files and starts it again afterwards, so you do not need to quit Winlestia first. Your settings in `%LOCALAPPDATA%\Panneaux` are kept. If terminal integration was already enabled, it stays checked.

## Silent installation

For scripts and deployment. No window is shown.

```powershell
$p = Start-Process .\WinlestiaSetup.exe '/S /D=C:\Apps\Winlestia' -PassThru
$null = $p.Handle; $p.WaitForExit(); $p.ExitCode
```

`/S` (or `--silent`) installs or updates; a new install uses the default settings, an update keeps yours. `/D=<folder>` chooses the folder: it must be the last argument, and needs no quotes even with spaces. Also available: `--repair`, `--uninstall` (with `--remove-data` to send your data to the Recycle Bin) and `--allow-downgrade`. A silent install does not start Winlestia unless it was already running. The log is `%TEMP%\WinlestiaSetup-silent.log`.

| Exit code | Meaning |
|---|---|
| 0 | Done |
| 1 | Failed, previous state restored |
| 2 | Cancelled |
| 3 | Failed, the installation is incomplete |
| 4 | Bad arguments or folder refused |
| 5 | Not enough disk space |
| 6 | A newer version is installed |
| 7 | This setup carries no program files |
| 8 | Another setup is running |
| 9 | Done with warnings (see the log) |
| 10 | Unsupported system (Windows 11 x64 required) |

## Uninstalling

Either run the setup again and choose **Uninstall**, or use **Settings, Apps, Installed apps, Winlestia**, or the "Uninstall Winlestia" Start menu entry (named in the language chosen at setup). Winlestia is closed, then the taskbar and File Explorer are restored, then the program files are removed. If an app or a locked file cannot be closed, nothing is changed. The files of a 2.0.0 install are deleted (the setup can install them again); files you added or changed in the folder stay. The files of an older install, which has no file list, go to the Recycle Bin.

### Your data

The uninstall screen asks what to do with it:

- **Keep my data**: settings, profile, wallpapers and Winjets stay on this PC. The settings folder is `%LOCALAPPDATA%\Panneaux` (the project's former name).
- **Delete my data**: the Winlestia data folders and backups also go to the Recycle Bin.

If the optional sensors service was installed in Program Files, removing it asks for UAC confirmation.

To reset without uninstalling, see [TROUBLESHOOTING.md](TROUBLESHOOTING.md#resetting-your-profile).
