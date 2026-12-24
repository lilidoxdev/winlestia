"""Screenshots of the real Winlestia Files (WPF) with English demo data.

A temporary copy of src/files is patched (demo names, en-US culture), built with its own capture bench (SelfTest=true) and
run on a private, never displayed desktop. The repository sources are not modified.

Usage, after `render_shell.py --export <walls>` (once as is, once with --theme clair):
    python docs/media/src/render_files.py --walls <walls> --work <scratch dir> --build
    python docs/media/src/render_files.py --walls <walls> --work <scratch dir>
Demo folders are created under C:/Demo (refused if it already exists) and removed afterwards.
"""
import argparse
import os
import shutil
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
sys.path.insert(0, str(HERE))
from render_shell import fond, run_hidden  # noqa: E402

DEMO = Path('C:/Demo')
NAMES = [
    ('"Atelier"', '"Studio"'),
    ('string top = Path.Combine(Path.GetTempPath(), "Winlestia-demo-" + Environment.ProcessId), demo',
     'string top = @"C:\\Demo\\Alex", demo'),
    ('Références visuelles pour la refonte de l\'identité', 'Visual references for the identity redesign'),
    ('Présentation client - version finale relue et corrigée (juin).pptx', 'Client presentation - final version (June).txt'),
    ('Itinéraire et réservations de l\'été.docx', 'Summer itinerary and bookings.md'),
    ('Plage au coucher du soleil.jpg', 'Sunset beach.jpg'), ('Randonnée.jpg', 'Hike.jpg'), ('Carte du trajet.pdf', 'Route map.txt'),
    ('Vidéo du port.mp4', 'Harbour video.mp4'), ('Photos de vacances', 'Holiday photos'), ('Factures 2026', 'Invoices 2026'),
    ('Site vitrine', 'Website'), ('Maquettes/accueil.txt', 'Mockups/home.txt'), ('"Maquettes"', '"Mockups"'), ('"Projets"', '"Projects"'),
    ('"Application"', '"App"'), ('Compte rendu.docx', 'Meeting notes.md'), ('Budget prévisionnel.xlsx', 'Budget forecast.csv'),
    ('Maquette accueil.png', 'Home mockup.png'), ('Bande-annonce.mp4', 'Trailer.mp4'), ('Ambiance.mp3', 'Ambience.mp3'),
    ('Sauvegarde.zip', 'Backup.zip'), ('Contrat signé.pdf', 'Signed contract.txt'), ('Lisez-moi.txt', 'Read me.txt'),
    ('"Falaise.png"', '"Cliff.png"'), ('"Brume.png"', '"Mist.png"'), ('"Nuit.png"', '"Night.png"'),
    ('"Système"', '"System"'), ('"Projets et archives"', '"Projects and archive"'), ('"Clé de démonstration"', '"Demo USB stick"'),
]
ENGLISH = '''
        SetProcessPreferredUILanguages(8, "en-US\\0", out _);
        var english = new System.Globalization.CultureInfo("en-US");
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = english;
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = System.Globalization.CultureInfo.CurrentUICulture = english;
'''
CONTENT = r'''
            File.WriteAllText(Path.Combine(demo, "Meeting notes.md"),
                "# Studio meeting\n\n- Review the new home page\n- Pick the colour palette\n- Plan the launch video\n\n"
                + "## Next steps\n\nAlex sends the mockups on Friday.\n");
            File.WriteAllText(Path.Combine(demo, "Notes.txt"), "Ideas for the next release.\n");
            File.WriteAllText(Path.Combine(demo, "Budget forecast.csv"), "item,amount\ndesign,1200\nhosting,240\n");
            foreach (var (picture, from) in new[] { ("Sunset beach.jpg", "claire"), ("Hike.jpg", "sombre") })
                File.Copy(Path.Combine(images, $"{from}-1920x1080.png"), Path.Combine(photos, picture), true);
'''


def patch(path, pairs):
    text = path.read_text(encoding='utf-8-sig')
    for old, new in pairs:
        text = text.replace(old, new)
    path.write_text(text, encoding='utf-8')


def build(work):
    tree = work / 'tree'
    shutil.rmtree(tree, ignore_errors=True)
    shutil.copytree(REPO / 'src/files', tree / 'src/files', ignore=shutil.ignore_patterns('bin', 'obj'))
    project = (tree / 'src/files/Winlestia.Files.csproj').read_text(encoding='utf-8-sig')
    for linked in project.split('Include="../backend/')[1:]:
        name = 'src/backend/' + linked.split('"')[0]
        (tree / name).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(REPO / name, tree / name)
    for name in ('global.json', 'Directory.Build.props'):
        shutil.copyfile(REPO / name, tree / name)
    final = tree / 'src/files/MainWindow.SelfTest.Final.cs'
    capture = tree / 'src/files/MainWindow.SelfTest.Capture.cs'
    patch(tree / 'src/files/Strings.cs', [('return "fr";', 'return "en";')])    # the bench forces French
    patch(final, NAMES + [('            string zip = Path.Combine', CONTENT + '            string zip = Path.Combine')])
    patch(capture, NAMES + [
        ('        ShowActivated = false;\n', ENGLISH + '        ShowActivated = false;\n'),
        ('    void PrepareCapture()', '    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]\n'
         '    static extern bool SetProcessPreferredUILanguages(uint flags, string languages, out uint count);\n\n'
         '    void PrepareCapture()'),
        ('using System;\n', 'using System;\nusing System.Runtime.InteropServices;\n')])
    subprocess.run(['dotnet', 'build', 'src/files/Winlestia.Files.csproj', '-c', 'Release', '-p:SelfTest=true', '-v', 'q',
                    '-nologo', '-o', str(work / 'bin')], cwd=tree, check=True)


def capture(work, walls):
    if DEMO.exists():
        sys.exit('C:/Demo already exists: not touching it')
    run = work / 'run'
    shutil.rmtree(run, ignore_errors=True)
    # The bench reads <walls>/../../v2/fonds for its pictures: repository wallpapers only.
    palettes, pictures = run / 'r/walls', run / 'v2/fonds'
    for folder in (palettes, pictures, run / 'data/Caelestia', run / 'shots', run / 'profile', run / 'tmp'):
        folder.mkdir(parents=True)
    for name, wall in (('img0', 'aurora'), ('claire', 'teal'), ('sombre', 'warm')):
        shutil.copyfile(fond(wall, 1920, 1080), pictures / f'{name}-1920x1080.png')
    for tone in ('sombre', 'clair'):
        shutil.copyfile(walls / f'shell-{tone}.json', palettes / f'shell-img0-profond-{tone}.json')
        shutil.copyfile(walls / f'palette-{tone}.json', palettes / f'palette-{tone}.json')
    (run / 'data/Caelestia/language.json').write_text('{"language": "en"}', encoding='utf-8')
    env = dict(os.environ, WINLESTIA_FILES_SELFTEST='final', WINLESTIA_FILES_PIPE=f'WinlestiaDocs{os.getpid()}',
               WINLESTIA_FILES_SHOTDIR=str(run / 'shots'), WINLESTIA_FILES_WALLDIR=str(palettes),
               WINLESTIA_FILES_DATA_DIR=str(run / 'data'), WINLESTIA_DATA_DIR=str(run / 'data'),
               WINLESTIA_FILES_GLASS_SHELL=str(palettes / 'shell-img0-profond-sombre.json'),
               USERPROFILE=str(run / 'profile'), APPDATA=str(run / 'data'), LOCALAPPDATA=str(run / 'data'),
               TEMP=str(run / 'tmp'), TMP=str(run / 'tmp'))
    DEMO.mkdir()
    try:
        run_hidden([str(work / 'bin/Winlestia.Files.exe')], env, run / 'log.txt', 420)
    finally:
        shutil.rmtree(DEMO, ignore_errors=True)
    print(f'{len(list((run / "shots").glob("*.png")))} shots in {run / "shots"}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--work', required=True, type=Path)
    parser.add_argument('--walls', required=True, type=Path)
    parser.add_argument('--build', action='store_true')
    args = parser.parse_args()
    if args.build:
        build(args.work.resolve())
    else:
        capture(args.work.resolve(), args.walls.resolve())
