# Winlestia — fabrique du setup
# PowerShell 7 / Windows 11. Reproduit exactement l'archive de release :
#   backend .NET auto-suffisant  +  frontend QML  +  Python 3.14 embarqué  +  Qt 6.12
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

# -CI : fabrication de verification sur runner CI. Les composants natifs ignores par git (MSVC requis) sont
# remplaces par des fichiers vides : le setup produit sert uniquement de test de fumee, jamais de livraison.
param([switch]$CI, [switch]$PayloadOnly)

$ErrorActionPreference = 'Stop'
$root    = Split-Path $PSScriptRoot -Parent
$payload = Join-Path $root 'build\payload'
$filesStage = Join-Path $root 'build\files-staging'
$pythonVersion = '3.14.10'
# SHA256 de python-3.14.10-embed-amd64.zip (MD5 fe8ef205f2e9c3ba44d0cf9954e1abd3 confirmé sur la page de release python.org)
$pythonSha256 = '90905e64a840557d8c1bc4f5b74db3d7ee85e3ffb217611cac1c7813acea4159'
# Version unique lue dans Directory.Build.props
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
if (-not $version) { throw 'Version introuvable dans Directory.Build.props.' }
$pythonUrl = "https://www.python.org/ftp/python/$pythonVersion/python-$pythonVersion-embed-amd64.zip"

# Fusionne un publish secondaire dans le dossier principal : ajoute les fichiers absents et les assemblies
# gérées dont l'AssemblyVersion est strictement supérieure ; Winlestia.Files.* est toujours copié.
function Merge-Publish([string]$Source, [string]$Dest) {
    $srcRoot = (Resolve-Path $Source).Path.TrimEnd('\')
    foreach ($f in Get-ChildItem $srcRoot -Recurse -File) {
        $rel = $f.FullName.Substring($srcRoot.Length).TrimStart('\')
        $target = Join-Path $Dest $rel
        $copy = $false
        if ($f.Name -like 'Winlestia.Files.*' -or -not (Test-Path $target)) { $copy = $true }
        else {
            try {
                $new = [Reflection.AssemblyName]::GetAssemblyName($f.FullName).Version
                $old = [Reflection.AssemblyName]::GetAssemblyName($target).Version
                if ($new -gt $old) { $copy = $true }
            } catch { }  # natif ou illisible : on garde la copie du backend
        }
        if ($copy) {
            New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
            Copy-Item $f.FullName $target -Force
        }
    }
}

Write-Host '→ Nettoyage' -ForegroundColor Cyan
Remove-Item -Recurse -Force $payload -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $payload | Out-Null

# Composants natifs (ignorés par git) : compilés au besoin AVANT le publish, qui copie ProcessAudio.dll.
# Source unique partagée avec la CI (tools/build-native.ps1). En mode -CI, les absents sont remplacés par des fichiers vides plus bas.
$nativeDir = Join-Path $root 'src\backend\native'
$missingNative = @('RETABLIR_BARRE_WINDOWS.exe','SECOURS_BUREAU.exe','GlassBackdrop.dll','ProcessAudio.dll') |
    Where-Object { -not (Test-Path (Join-Path $nativeDir $_)) }
# MSVC is also required to compile material-color-utilities for the embedded Python 3.14 runtime.
$msvcMissing = -not (Get-Command cl.exe -ErrorAction SilentlyContinue)
$cmakeMissing = -not (Get-Command cmake.exe -ErrorAction SilentlyContinue)
if ($missingNative -and -not $CI) {
    & (Join-Path $root 'tools\build-native.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Native helper compilation failed.' }
}
elseif ($msvcMissing -or $cmakeMissing) {
    # Native tools may already exist in the workspace; initialize the environment without rebuilding them.
    & (Join-Path $root 'tools\build-native.ps1') -InitializeOnly
    if ($LASTEXITCODE -ne 0) { throw 'Native/MSVC initialization failed.' }
}

Write-Host '→ Backend .NET 10 (auto-suffisant)' -ForegroundColor Cyan
dotnet publish (Join-Path $root 'src\backend\Panneaux.Glass.csproj') `
    -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=none -p:DebugSymbols=false `
    -o (Join-Path $payload 'Glass-v5') --nologo
if ($LASTEXITCODE -ne 0) { throw 'Compilation du backend échouée.' }

Write-Host '→ Winlestia Fichiers (.NET 10, auto-suffisant)' -ForegroundColor Cyan
dotnet publish (Join-Path $root 'src\files\Winlestia.Files.csproj') `
    -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=none -p:DebugSymbols=false `
    -o $filesStage --nologo
if ($LASTEXITCODE -ne 0) { throw 'Compilation de Winlestia Fichiers échouée.' }
Merge-Publish $filesStage (Join-Path $payload 'Glass-v5')
Remove-Item -Recurse -Force $filesStage -ErrorAction SilentlyContinue

Write-Host '→ Commande winlestia.exe (.NET 10, auto-suffisant)' -ForegroundColor Cyan
dotnet publish (Join-Path $root 'src\cli\winlestia.csproj') `
    -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none `
    -o (Join-Path $payload 'Glass-v5') --nologo
if ($LASTEXITCODE -ne 0) { throw 'Compilation de winlestia.exe échouée.' }

Write-Host '→ Assistant de capteurs (Sensors, sous-dossier de Glass-v5)' -ForegroundColor Cyan
dotnet publish (Join-Path $root 'src\sensors\Winlestia.Sensors.csproj') `
    -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=none -p:DebugSymbols=false `
    -o (Join-Path $payload 'Glass-v5\Sensors') --nologo
if ($LASTEXITCODE -ne 0) { throw "Compilation de l'assistant de capteurs échouée." }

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

# Fichiers attendus à côté de l’exécutable mais hors du publish
Copy-Item (Join-Path $root 'src\backend\Inventory.ps1')          (Join-Path $payload 'Glass-v5') -Force
Copy-Item (Join-Path $root 'src\backend\native\*.dll')          (Join-Path $payload 'Glass-v5') -Force
Copy-Item (Join-Path $root 'src\backend\native\*.exe')          (Join-Path $payload 'Glass-v5') -Force
# Marqueur lu par le backend : démarrage en mode Qt même sans argument
New-Item -ItemType File -Force -Path (Join-Path $payload 'Glass-v5\caelestia.enabled') | Out-Null

# Un lancement de test pendant la fabrication laisserait catalogue, journal et réglages
# personnels dans le payload : ils ne doivent jamais partir chez quelqu'un d'autre.
foreach ($leak in 'catalog.json', 'preferences-glass.json', 'taskbar-session.json', 'taskbar-state.json') {
    Remove-Item -Force (Join-Path (Join-Path $payload 'Glass-v5') $leak) -ErrorAction SilentlyContinue
}
Get-ChildItem (Join-Path $payload 'Glass-v5') -Filter '*.log' -ErrorAction SilentlyContinue | Remove-Item -Force

Write-Host '→ Frontend QML' -ForegroundColor Cyan
# Verre natif Qt (ignoré par git) : sans lui native_glass.py retombe sans flou natif. Copié avec le frontend.
$qtGlass = Join-Path $root 'build\QtGlassBackdrop.dll'
if ($CI -and -not (Test-Path $qtGlass)) {
    Write-Warning 'CI : QtGlassBackdrop.dll absent, remplace par un fichier vide (setup de fumee).'
    New-Item -ItemType File -Force -Path $qtGlass | Out-Null
}
if (-not (Test-Path $qtGlass)) {
    cmd /c (Join-Path $root 'src\native\qtglass\build-qt-glass.cmd')
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $qtGlass)) {
        throw "QtGlassBackdrop.dll manquant dans build : compilation (src\native\qtglass\build-qt-glass.cmd) echouee." }
}
$frontDest = Join-Path $payload 'Caelestia-Windows'
robocopy (Join-Path $root 'src\frontend') $frontDest /E /NFL /NDL /NJH /NJS /NP `
    /XD '.venv' 'validation-*' 'checkpoint-*' '__pycache__' '/XF' '*.zip' '*.pyc' | Out-Null
# La DLL est produite dans build\ : elle doit finir a cote des modules du frontend (native_glass.default_library).
Copy-Item -LiteralPath $qtGlass -Destination $frontDest -Force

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
@('python314.zip', '.', '..\..', 'Lib\site-packages', 'import site') -join "`r`n" |
    Set-Content -Path (Join-Path $pyDir 'python314._pth') -Encoding ASCII

Write-Host '→ Build environment Python' -ForegroundColor Cyan
$pythonBuildEnv = Join-Path $root 'build\python-build-venv'
if (-not (Test-Path (Join-Path $pythonBuildEnv 'Scripts\python.exe'))) {
    python -m venv $pythonBuildEnv
    if ($LASTEXITCODE -ne 0) { throw 'Création de l’environnement de build Python échouée.' }
}
$buildPython = Join-Path $pythonBuildEnv 'Scripts\python.exe'
& $buildPython -m pip install --disable-pip-version-check --no-deps --require-hashes -r (Join-Path $root 'src\frontend\requirements-build.lock.txt')
if ($LASTEXITCODE -ne 0) { throw "Installation des dépendances de build Python échouée." }
if (-not (Get-Command cmake.exe -ErrorAction SilentlyContinue)) {
    throw 'CMake is required to build material-color-utilities. Install the C++ CMake tools component in Visual Studio Build Tools.'
}
Write-Host '→ Dépendances Python (hash-locked)' -ForegroundColor Cyan
& $buildPython -m pip install --target (Join-Path $pyDir 'Lib\site-packages') --no-build-isolation --no-warn-script-location --disable-pip-version-check --no-deps --require-hashes -r (Join-Path $root 'src\frontend\requirements.lock.txt')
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
if ($probeCode -ne 0) { throw "Le frontend ne s'importe pas depuis le payload : vérifie python314._pth." }

Write-Host 'Terminal Winlestia' -ForegroundColor Cyan
$terminalDest = Join-Path $payload 'Winlestia-Terminal'
New-Item -ItemType Directory -Force -Path $terminalDest | Out-Null
foreach ($file in 'Profile.ps1','Banner.ps1','Colors.ps1','ConfigurePackagedCmd.ps1','Configure-Policy.ps1','sync_theme.py','install.py',
    'theme-template.json','winlestia.ico') {
    Copy-Item (Join-Path $root "src\terminal\$file") $terminalDest -Force
}
foreach ($dir in 'clink','clink-profile') {
    $terminalSrc = Join-Path $root "src\terminal\$dir"
    $terminalDst = Join-Path $terminalDest $dir
    robocopy $terminalSrc $terminalDst /E /NFL /NDL /NJH /NJS /NP /XF '*.log' '*history*' '*.tmp' 'clink_errorlevel*' | Out-Null
}
Write-Host 'Winjets inclus' -ForegroundColor Cyan
$winjetsDest = Join-Path $payload 'Winjets\builtin'
New-Item -ItemType Directory -Force -Path $winjetsDest | Out-Null
robocopy (Join-Path $root 'src\winjets\builtin') $winjetsDest /E /NFL /NDL /NJH /NJS /NP /XF '*.log' '*.tmp' | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copie des Winjets inclus échouée (robocopy $LASTEXITCODE)." }
$LASTEXITCODE = 0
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
