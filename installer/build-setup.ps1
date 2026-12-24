# Construit WinlestiaSetup.exe (nom de la 1.0.4, repris par liens et documentation ; autonome, win-x64), seul installateur publié.
# Reutilise installer\build.ps1 pour build\payload, le verifie, puis l'integre a l'exe.
#   .\build-setup.ps1                     exe complet dans build\setup
#   .\build-setup.ps1 -SkipPayloadBuild   reutilise un build\payload existant
#   .\build-setup.ps1 -Demo               interface seule, sans contenu (WinlestiaSetup-demo.exe, a lancer avec --demo)
param([switch]$SkipPayloadBuild, [switch]$Demo, [string]$Out = "")

$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$root = Split-Path $here -Parent
$proj = Join-Path $here 'WinlestiaSetup\WinlestiaSetup.csproj'
$zip = Join-Path $here 'WinlestiaSetup\payload.zip'
if (-not $Out) { $Out = Join-Path $root 'build\setup' }
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version | Select-Object -First 1
if (-not $version) { throw 'Version absente de Directory.Build.props' }

# dotnet cherche global.json depuis le dossier courant : on compile depuis le depot, avec une sortie en chemin absolu.
function Publish-Setup([string]$Dest) {
    Push-Location -LiteralPath $here
    try {
        dotnet publish $proj -c Release -r win-x64 --self-contained -o $Dest -nologo
        if ($LASTEXITCODE) { throw "dotnet publish failed ($LASTEXITCODE)" }
    } finally { Pop-Location }
}

if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$stub = Join-Path $root 'build\setup-stub'
Publish-Setup $stub
if ($Demo) {
    Copy-Item (Join-Path $stub 'WinlestiaSetup.exe') (Join-Path $Out 'WinlestiaSetup-demo.exe') -Force
    Write-Host "Demo (sans contenu) : $Out\WinlestiaSetup-demo.exe"
    exit 0
}

if (-not $SkipPayloadBuild) { & (Join-Path $here 'build.ps1') -PayloadOnly
    if ($LASTEXITCODE) { throw "build.ps1 failed ($LASTEXITCODE)" } }
$payload = Join-Path $root 'build\payload'
if (-not (Test-Path $payload)) { throw "Missing $payload. Run without -SkipPayloadBuild." }

# Dossier de staging avec la disposition que l'installateur extrait dans le dossier d'installation.
$stage = Join-Path $root 'build\payload-stage'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item $stage -ItemType Directory | Out-Null
foreach ($d in 'Glass-v5', 'Caelestia-Windows', 'Winlestia-Terminal') { Copy-Item (Join-Path $payload $d) (Join-Path $stage $d) -Recurse }
New-Item (Join-Path $stage 'Winjets') -ItemType Directory | Out-Null
Copy-Item (Join-Path $payload 'Winjets\builtin') (Join-Path $stage 'Winjets\builtin') -Recurse
Copy-Item (Join-Path $root 'assets\wallpapers') (Join-Path $stage 'wallpapers') -Recurse
foreach ($f in 'LICENSE', 'THIRD_PARTY_NOTICES.md', 'src\backend\LICENSE-CAELESTIA.txt', 'src\backend\CAELESTIA-NOTICES.md') {
    Copy-Item (Join-Path $root $f) $stage
}
Copy-Item (Join-Path $here 'Close-Winlestia.ps1') $stage
Copy-Item (Join-Path $here 'Restore-FolderHandler.ps1') $stage
# Un build\payload ancien peut encore contenir les tests du frontend.
$tests = Join-Path $stage 'Caelestia-Windows\tests'
if (Test-Path $tests) { Remove-Item $tests -Recurse -Force }

# Runtime Visual C++ a cote de ceux qui l'importent (dictee, MonoPosix, modules Python) : un PC neuf ne l'a pas.
# Les DLL viennent des roues PySide6 et shiboken6 deja livrees. L'installateur est x64 : pas de natifs ARM ni x86.
foreach ($arch in 'win-arm64', 'win-x86', 'win-arm') {
    $unused = Join-Path $stage "Glass-v5\runtimes\$arch"
    if (Test-Path $unused) { Remove-Item $unused -Recurse -Force }
}
$scripts = Join-Path $stage 'Caelestia-Windows\.venv\Scripts'
$packages = Join-Path $scripts 'Lib\site-packages'
foreach ($name in 'msvcp140.dll', 'msvcp140_1.dll', 'vcruntime140.dll', 'vcruntime140_1.dll', 'vcomp140.dll') {
    $source = 'PySide6', 'shiboken6' | ForEach-Object { Join-Path $packages "$_\$name" } | Where-Object { Test-Path $_ } |
        Select-Object -First 1
    if (-not $source) { throw "Runtime Visual C++ introuvable dans le paquet : $name" }
    foreach ($dir in (Join-Path $stage 'Glass-v5'), $scripts) {
        if (-not (Test-Path (Join-Path $dir $name))) { Copy-Item $source (Join-Path $dir $name) }
    }
}

# Controles du paquet : fichiers requis, shaders, QML chargeable, DLL Visual C++ livrees.
. (Join-Path $here 'Deploy-Core.ps1')
Test-StageFiles $stage
$front = Join-Path $root 'src\frontend'
$shaders = @(Get-ChildItem $front -Recurse -Filter *.qsb | Where-Object { $_.FullName -notmatch '\\(\.venv|tests|validation-[^\\]*)\\' })
$lost = @($shaders | Where-Object { -not (Test-Path (Join-Path $stage ('Caelestia-Windows' + $_.FullName.Substring($front.Length)))) })
if (-not $shaders -or $lost) { throw "Shaders .qsb absents du paquet : $($lost.Name -join ', ')" }
$python = Join-Path $stage 'Caelestia-Windows\.venv\Scripts\python.exe'
Test-StageQml $stage $python
& $python -I -B (Join-Path $here 'Test-PeImports.py') $stage
if ($LASTEXITCODE) { throw 'DLL Visual C++ manquantes dans le paquet' }
Get-ChildItem $stage -Recurse -Include '__pycache__' -Directory | Remove-Item -Recurse -Force
Get-ChildItem $stage -Recurse -Include '*.pyc' -File | Remove-Item -Force

# Le desinstalleur pose dans <dossier>\Setup est l'exe sans contenu : pas de copie complete de l'installateur.
New-Item (Join-Path $stage 'Setup') -ItemType Directory | Out-Null
Copy-Item (Join-Path $stub 'WinlestiaSetup.exe') (Join-Path $stage 'Setup')

Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
    Write-Host ("payload.zip: {0:N1} MB" -f ((Get-Item $zip).Length / 1MB))
    $full = Join-Path $root 'build\setup-full'
    Publish-Setup $full
    $exe = Join-Path $Out 'WinlestiaSetup.exe'
    Copy-Item (Join-Path $full 'WinlestiaSetup.exe') $exe -Force
} finally {
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
}
# Plafond de telechargement de la mise a jour integree (UpdateChecker.MaxDownload).
$size = (Get-Item $exe).Length
if ($size -gt 600MB) { throw "Installateur trop gros pour la mise a jour integree : $size octets" }
Write-Host ("Output: {0} ({1:N1} MB)" -f $exe, ($size / 1MB))
