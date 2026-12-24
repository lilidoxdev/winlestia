# WinlestiaSetup

Custom installer for Winlestia. One window, no Windows chrome, DWM backdrop, animated step transitions. It replaces the Inno Setup wizard (`installer/Winlestia.iss` is kept).

## Why WPF on .NET 8

- Same stack as the backend (C#, .NET 8). No new toolchain, and the project builds with the SDK already used for `src/backend`.
- Published self-contained and single file for win-x64: nothing to install first, no .NET runtime prerequisite on the target PC.
- WinUI 3 was considered. Unpackaged, it needs the Windows App SDK runtime or its bootstrapper on the target machine, which defeats a one-file installer.
- Qt or PySide would also work visually, but would add about 100 MB to an installer that is otherwise small.

## Window and motion

- Borderless window (`WindowChrome`, caption height 0). Backdrop through `DwmSetWindowAttribute`: `DWMWA_SYSTEMBACKDROP_TYPE` (38) set to acrylic, falling back to Mica, plus `DWMWA_WINDOW_CORNER_PREFERENCE` (33) for rounded corners and `DWMWA_USE_IMMERSIVE_DARK_MODE` (20).
- Palette derived from the wallpaper (dominant hue, one accent). Falls back to a fixed hue if the wallpaper cannot be read. `--wallpaper <file>` overrides it.
- Step transitions are one eased value (`CubicEase`, ease-out, 300 ms) driving a slide and a fade. They are skipped when `SystemParameters.ClientAreaAnimation` is off, or with `--no-motion`.
- The only looping animation is the progress bar while the installation runs.

## Usage

```
WinlestiaSetup.exe                                install, update or repair
WinlestiaSetup.exe /S [/D=<folder>]     silent (/D last, spaces allowed, no quotes needed); --silent also works
    --repair  --uninstall  --remove-data  --allow-downgrade
<folder>\Setup\WinlestiaSetup.exe --uninstall [--silent] [--remove-data]
--demo | --dry-run    full journey, writes nothing
```

Silent exit codes: 0 ok, 1 failed and previous install restored, 2 cancelled, 3 failed midway (run again), 4 bad arguments or folder, 5 disk space, 6 downgrade refused, 7 no payload, 8 another setup is running, 9 done with warnings (see the log), 10 unsupported system (install and repair need Windows 11 build 22000+, x64; uninstall does not). Winlestia is started again after any run, successful or not, only if it was running before. A silent uninstall started from inside the install folder returns 0 as soon as the temporary copy is launched. Removing the sensors service elevates only the copy under Program Files; in silent mode without administrator rights it is left in place with a warning.

## Payload

`build-setup.ps1` runs `installer/build.ps1 -PayloadOnly`, checks the package (required files, `.qsb` shaders, QML, Visual C++ DLLs), embeds it and writes `build\setup\WinlestiaSetup.exe`. The uninstaller placed in `Setup\` is the same program without payload. `-Demo` builds an exe without content; such an exe refuses to run without `--demo`.

## Screens

- Welcome: language (fr, en, es, ru), then Install, Quick install or Custom. With an existing install: Update (or downgrade), Repair, Uninstall.
- Install: Location, Appearance, Summary (Quick install goes straight to Summary). Custom adds Desktop (taskbar, dock, pill, rails) and System (folders, startup, shortcuts, CLI, terminal, name).
- Summary links to the licence. Then Progress and Done (warnings; journal and Try again after a failure, Launch after success).
- Uninstall: confirmation (keep or remove data), Progress, Done.
- On update the initial values are the ones in place; the app language only changes if one is picked on the Welcome screen.

## Engine

`Core/Contract.cs` is the interface used by the UI. Only one setup runs at a time (named mutex held by the engine). Files are extracted into `<folder>\.winlestia-tx`, the app is closed with the packaged `Close-Winlestia.ps1`, then files are swapped by rename. Any failure or cancellation before the commit restores the previous files and the Windows taskbar; an interrupted run is finished or undone by the next one. The transaction folder is renamed before being deleted. If Windows stops during the swap, a per-user `RunOnce` entry runs this setup again at the next logon to finish or undo it; if the setup file is gone nothing is shown, and running any Winlestia setup by hand repairs. Settings, shortcuts, task and registry come after the commit and only produce warnings. Tests: `tests/Winlestia.Tests/InstallerEngineTests.cs` and `InstallerReviewTests.cs` (sandbox).

`install-manifest.txt` lists every shipped file; files that can change at run time (wallpapers, terminal palette, `clink_settings`) carry their SHA-256 and are updated or removed only while unchanged. Old files of an install without a manifest go to the Recycle Bin, or, if that fails, to `Winlestia-anciens-fichiers-<date>` inside the folder.

## Disk and temporary space

The setup is a single file of about 440 MB. Files are extracted from memory straight into `<folder>\.winlestia-tx`, on the install drive. `%TEMP%` (which may be another drive) receives the WPF native libraries of the single file (about 9 MB) and, for a silent uninstall run from the install folder, a copy of the small `Setup\WinlestiaSetup.exe` (about 70 MB): 100 MB free is required there. If `%TEMP%` is too full for the native libraries, the program cannot start at all. The whole payload is held in memory while the setup runs.

## Languages

`Strings/<lang>.json` for fr, en, es, ru. A missing key or an unknown language falls back to English. A `Strings` folder next to the exe overrides the embedded files.

## Options and config keys

| Option | Key in `preferences-glass.json` | Default |
| --- | --- | --- |
| Windows taskbar replacement | `ReplaceTaskbar` | on |
| Dock | `DockVisible` | on |
| Pill | `Pill` | on |
| Side rails | `SocialRailVisible`, `BookmarksRailVisible` | on |
| Glass style, theme, automatic theme | `GlassStyle`, `Theme`, `AutoTheme` | profond, nuit, off |
| Folders opened by Winlestia Files | `FilesDefaultHandler` | on |
| Terminal integration | none (runs the terminal integration script) | off |

## Uninstall safety

- Order: restore the taskbar, remove the task, close the app, undo folder handler, terminal and sensors service, clean the registry and PATH, remove shortcuts, remove program files.
- Only shipped files are removed (or, without a manifest, the program folders, sent to the Recycle Bin). Junctions are never followed. User files stay, with a `winlestia-restes.txt` marker so the folder can be reused.
- Data is kept unless removal is asked, and then goes to the Recycle Bin.
- The app is closed and locked files are checked before anything changes; a refused uninstall changes nothing. Run silently from the install folder, the caller waits and gets the real exit code.

## Screenshots

`--screenshots` uses `RenderTargetBitmap`, which cannot capture DWM effects, so the acrylic backdrop in those PNGs is simulated with the blurred wallpaper. The real window uses DWM. Output also includes 18 transition frames, six picked frames and a 6x slowed MP4/GIF (needs `ffmpeg` on PATH).

## Limits

- Not signed: SmartScreen warns, and the in-app updater refuses an unsigned setup.
- The temporary copy of the uninstaller in `%TEMP%` is removed a few seconds after it closes.
- Glyph icons come from Segoe Fluent Icons (Windows 11).
