# Winlestia — fabrique du setup
# PowerShell 7 / Windows 11. Reproduit exactement l'archive de release :
#   backend .NET auto-suffisant  +  frontend QML  +  Python 3.12 embarqué  +  Qt 6.10
# Sortie : build\out\Winlestia-Setup-<version>.exe
#
# Build neutre (obligatoire pour une release publique) : les chemins de construction finissent
# dans les .pyc, les DLL natives et les .pdb. Construire donc depuis un emplacement sans nom
# d'utilisateur, jamais depuis le dossier personnel :
#   git clone --no-hardlinks <depot> C:\wl-build\src   (ou git worktree add --detach, au commit final)
#   cmd /c src\backend\build-backdrop.cmd, build-process-audio.cmd, build-rescue.cmd, build-taskbar-rescue.cmd
#   cmd /c src\native\qtglass\build-qt-glass.cmd   (verre natif Qt : build\QtGlassBackdrop.dll, ignore par git)
#   $env:TEMP = $env:TMP = 'C:\wl-build\tmp'; $env:NUGET_PACKAGES = 'C:\wl-build\nuget'; $env:PIP_CACHE_DIR = 'C:\wl-build\pip'
#   pwsh C:\wl-build\src\installer\build.ps1
# Aucun .pdb ni lanceur pip n'est livre. Verifier ensuite que build\payload ne contient ni le nom
# d'utilisateur ni C:\Users\ (UTF-8 et UTF-16LE).

# -CI : fabrication de verification sur runner CI. Un composant natif du backend absent est remplace par un fichier vide
# (avec avertissement) : le setup produit sert uniquement de test de fumee, jamais de livraison.
param([switch]$CI, [switch]$PayloadOnly)

$ErrorActionPreference = 'Stop'
$root    = Split-Path $PSScriptRoot -Parent
$payload = Join-Path $root 'build\payload'
$filesStage = Join-Path $root 'build\files-staging'
$pythonVersion = '3.12.10'
# SHA256 de python-3.12.10-embed-amd64.zip (MD5 fe8ef205f2e9c3ba44d0cf9954e1abd3 confirmé sur la page de release python.org)
$pythonSha256 = '4acbed6dd1c744b0376e3b1cf57ce906f9dc9e95e68824584c8099a63025a3c3'
# Version unique lue dans Directory.Build.props
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
if (-not $version) { throw 'Version introuvable dans Directory.Build.props.' }
$pythonUrl = "https://www.python.org/ftp/python/$pythonVersion/python-$pythonVersion-embed-amd64.zip"

. (Join-Path $PSScriptRoot 'Stage.ps1')

Write-Host '→ Nettoyage' -ForegroundColor Cyan
Remove-Item -Recurse -Force $payload -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $payload | Out-Null

# Composants natifs (ignorés par git) : recompilés si leurs sources ont changé, AVANT le publish qui copie ProcessAudio.dll.
# Source unique partagée avec la CI (tools/build-native.ps1). En mode -CI, les absents du backend sont remplacés par des
# fichiers vides plus bas ; QtGlassBackdrop.dll est toujours compilé pour de vrai.
if ($CI) { & (Join-Path $root 'tools\build-native.ps1') -QtOnly }
else { & (Join-Path $root 'tools\build-native.ps1') }

Publish-Winlestia $root (Join-Path $payload 'Glass-v5') $filesStage -NoPdb

# Composants natifs précompilés (ignorés par git) : sans eux le setup serait livré sans outil de restauration.
$nativeDir = Join-Path $root 'src\backend\native'
foreach ($required in 'RETABLIR_BARRE_WINDOWS.exe','SECOURS_BUREAU.exe','GlassBackdrop.dll') {
    if ($CI -and -not (Test-Path (Join-Path $nativeDir $required))) {
        Write-Warning "CI : $required absent, remplace par un fichier vide (setup de fumee)."
        New-Item -ItemType File -Force -Path (Join-Path $nativeDir $required) | Out-Null
    }
    if (-not (Test-Path (Join-Path $nativeDir $required))) {
        throw ("Composant natif manquant : $required dans $nativeDir. " +
            "Copie-le depuis une installation de Winlestia (Glass-v5) ou recompile-le (voir native\README.md).")
    }
}

# Un RETABLIR_BARRE_WINDOWS.exe périmé ne doit pas être livré (en -CI il n'est pas recompilé : rien à vérifier).
$backend = Join-Path $root 'src\backend'
if (-not $CI -and -not (Test-NativeCurrent (Join-Path $backend 'build-taskbar-rescue.cmd') (Join-Path $backend 'TaskbarRescue.cpp') (
        Join-Path $nativeDir 'RETABLIR_BARRE_WINDOWS.exe'))) {
    throw "RETABLIR_BARRE_WINDOWS.exe ne correspond pas à ses sources : relance tools\build-native.ps1."
}

Copy-BackendExtras $root (Join-Path $payload 'Glass-v5')
Remove-StageLeaks (Join-Path $payload 'Glass-v5')

Write-Host '→ Frontend QML' -ForegroundColor Cyan
$frontDest = Join-Path $payload 'Caelestia-Windows'
Copy-Frontend $root $frontDest

Write-Host '→ Python embarqué' -ForegroundColor Cyan
$pyDir = Join-Path $frontDest '.venv\Scripts'
New-Item -ItemType Directory -Force -Path $pyDir | Out-Null
$zip = Join-Path $env:TEMP "python-$pythonVersion-embed-amd64.zip"
if (-not (Test-Path $zip)) { Invoke-WebRequest $pythonUrl -OutFile $zip }
$actualSha = (Get-FileHash -Algorithm SHA256 -Path $zip).Hash
if ($actualSha -ne $pythonSha256) {
    Remove-Item -Force $zip -ErrorAction SilentlyContinue
    throw "SHA256 de l'archive Python invalide : attendu $pythonSha256, obtenu $actualSha."
}
Expand-Archive -Path $zip -DestinationPath $pyDir -Force
# Le backend lance `.venv\Scripts\pythonw.exe` : la distribution embarquée vit donc dans Scripts.
# `..\..` est indispensable : sans lui, un `._pth` retire le dossier du script de sys.path
# et frontend.py ne trouve plus ses propres modules (`interaction`, `search`, …).
@('python312.zip', '.', '..\..', 'Lib\site-packages', 'import site') -join "`r`n" |
    Set-Content -Path (Join-Path $pyDir 'python312._pth') -Encoding ASCII

Write-Host '→ Dépendances Python' -ForegroundColor Cyan
python -m pip install --target (Join-Path $pyDir 'Lib\site-packages') `
    --no-warn-script-location --disable-pip-version-check --only-binary=:all: --no-deps --require-hashes `
    -r (Join-Path $root 'src\frontend\requirements.lock.txt')
if ($LASTEXITCODE -ne 0) { throw 'Installation des dépendances Python échouée.' }

# Allègement : modules Qt que le frontend n’importe jamais
$site = Join-Path $pyDir 'Lib\site-packages\PySide6'
foreach ($dir in 'resources', 'translations', 'QtAsyncio', 'include', 'scripts') {
    Remove-Item -Recurse -Force (Join-Path $site $dir) -ErrorAction SilentlyContinue
}
foreach ($qml in 'QtWebEngine', 'Qt3D*', 'QtCharts', 'QtQuick3D', 'QtMultimedia', 'QtPdf', 'QtDataVisualization', 'QtGraphs') {
    Remove-Item -Recurse -Force (Join-Path $site "qml\$qml") -ErrorAction SilentlyContinue
}
Get-ChildItem $site -Filter 'Qt6WebEngine*.dll'   | Remove-Item -Force
Get-ChildItem $site -Filter 'Qt6Pdf.dll'          | Remove-Item -Force
Get-ChildItem $site -Filter 'Qt63D*.dll'          | Remove-Item -Force
Get-ChildItem $site -Filter 'Qt6Quick3D*.dll'     | Remove-Item -Force
Get-ChildItem $site -Filter 'Qt6Charts*.dll'      | Remove-Item -Force
Get-ChildItem $site -Filter 'Qt6Multimedia*.dll'  | Remove-Item -Force
Get-ChildItem $site -Filter '*.pyd' | Where-Object { $_.Name -match 'WebEngine|Pdf|3D|Quick3D|Charts|Multimedia|DataVisualization|Graphs'
} | Remove-Item -Force

# Lanceurs pip (pyside6-*.exe, f2py.exe...) : outils de developpement, jamais lances par l'application,
# et chacun embarque le chemin de l'interpreteur de construction.
Remove-Item -Recurse -Force (Join-Path $pyDir 'Lib\site-packages\bin') -ErrorAction SilentlyContinue
Get-ChildItem $payload -Recurse -Filter '*.pdb' -ErrorAction SilentlyContinue | Remove-Item -Force

Write-Host '→ Vérification du runtime embarqué' -ForegroundColor Cyan
& (Join-Path $pyDir 'python.exe') -c "import PySide6, numpy, PIL, material_color_utilities; print('runtime ok', PySide6.__version__)"
if ($LASTEXITCODE -ne 0) { throw 'Le runtime Python embarqué ne démarre pas.' }

# Le contrôle qui manquait : le frontend doit s'importer depuis le payload, pas
# seulement depuis le venv de développement. Lancé comme un script, pour que
# sys.path soit exactement celui de l'installation.
Write-Host '→ Vérification du frontend dans le payload' -ForegroundColor Cyan
$probe = Join-Path $frontDest '_probe.py'
Set-Content -LiteralPath $probe -Encoding ASCII -Value @'
import interaction, search, live_model, capture_native, wallpaper_theme, native_glass, surface_geometry
import win_native, bridge_client, windows_player
from PySide6.QtQuick import QQuickWindow
print('frontend ok')
'@
& (Join-Path $pyDir 'python.exe') $probe
$probeCode = $LASTEXITCODE
Remove-Item -LiteralPath $probe -Force -ErrorAction SilentlyContinue
if ($probeCode -ne 0) { throw "Le frontend ne s'importe pas depuis le payload : vérifie python312._pth." }

Write-Host 'Terminal Winlestia' -ForegroundColor Cyan
Copy-Terminal $root (Join-Path $payload 'Winlestia-Terminal')
Write-Host 'Winjets inclus' -ForegroundColor Cyan
Copy-BuiltinWinjets $root (Join-Path $payload 'Winjets\builtin')
if ($PayloadOnly) { Write-Host "`nTerminé : build\payload (setup Inno ignoré)" -ForegroundColor Green; exit 0 }
Write-Host '→ Compilation du setup' -ForegroundColor Cyan
$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 introuvable : winget install JRSoftware.InnoSetup' }
& $iscc /Qp "/DAppVersion=$version" (Join-Path $PSScriptRoot 'Winlestia.iss')
if ($LASTEXITCODE -ne 0) { throw 'Compilation Inno Setup échouée.' }

Write-Host "`nTerminé : build\out\Winlestia-Setup-$version.exe" -ForegroundColor Green
