# Illustrations

**`v2-*.webp` and `../media/demo-preview.webp`** are renders of the real Winlestia 2.x interface (the QML shell and the Winlestia Files application) with demo data: a user named "Alex", a "Demo network", made-up apps, tracks, folders and readings, and the wallpapers in `docs/media/src/`. They are rendered off screen on a private desktop, so what Windows normally draws is composed by the scripts: the wallpaper, the blur behind the panels and the context menus. The animation is a cross-fade between still renders.

`../media/banner.webp` is a title card made in HTML/CSS (`docs/media/src/banner.html`).

The other images here and the two videos are older **motion-design illustrations made in HTML/CSS** (v0.9.0 design), not captures of a running Winlestia.

## Regenerating

With the test venv (PySide6 and Pillow), Windows, Microsoft Edge and, for Winlestia Files, the .NET 8 SDK:

```
python docs/media/src/render_shell.py --out <renders> [--scene ...] [--wall aurora,teal,warm] [--style profond] [--export <walls>]
python docs/media/src/render_files.py --walls <walls> --work <scratch> --build
python docs/media/src/render_files.py --walls <walls> --work <scratch>
python docs/media/src/render_alttab.py <renders>/aurora-profond/alttab.png
python docs/media/src/compose_images.py <renders> --files <scratch>/run/shots
```

`<walls>` needs two exports, one as is and one with `--theme clair`. Render the `dock` scene before the desktop scenes so app icons are loaded. Older stills and videos: `docs/media/src/render.ps1` and `docs/media/src/video/`. Font: Rubik (OFL), see `THIRD_PARTY_NOTICES.md`.
