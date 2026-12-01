# Compile les composants natifs (MSVC) dans src\backend\native. Source unique pour build.ps1 et la CI.
# Reutilise src\backend\build-*.cmd. Sans cl.exe dans le PATH, charge l'environnement via vswhere.
param([switch]$InitializeOnly)

$ErrorActionPreference = 'Stop'
$backend = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\backend'
$native  = Join-Path $backend 'native'
New-Item -ItemType Directory -Force -Path $native | Out-Null

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = if (Test-Path $vswhere) {
    & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
}
if ($vs) {
    # Add the CMake/Ninja binaries installed by the C++ CMake tools component.
    foreach ($relative in @(
        'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin',
        'Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja'
    )) {
        $candidate = Join-Path $vs $relative
        if (Test-Path $candidate) { $env:PATH = "$candidate;$env:PATH" }
    }
}
if (-not (Get-Command cl.exe -ErrorAction SilentlyContinue)) {
    if (-not $vs) { throw 'MSVC x64 tools were not found. Install the Visual C++ build tools workload.' }
    $vcvars = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
    # Un .cmd temporaire évite les différences de guillemets entre Windows PowerShell et pwsh 7.
    $probe = Join-Path ([IO.Path]::GetTempPath()) "vcvars-$PID.cmd"
    Set-Content -Path $probe -Encoding ascii -Value "@call `"$vcvars`" >nul`r`n@set"
    try {
        & $probe | ForEach-Object {
            if ($_ -match '^([^=]+)=(.*)
foreach ($s in 'build-backdrop','build-process-audio','build-rescue','build-taskbar-rescue') {
    Write-Host "-> $s" -ForegroundColor Cyan
    & (Join-Path $backend "$s.cmd")
    if ($LASTEXITCODE -ne 0) { throw "Native build failed: $s" }
}
foreach ($f in 'GlassBackdrop.dll','SECOURS_BUREAU.exe','RETABLIR_BARRE_WINDOWS.exe') {
    $src = Join-Path $backend $f
    if (Test-Path $src) { Move-Item $src $native -Force }
}
foreach ($f in 'GlassBackdrop.dll','ProcessAudio.dll','SECOURS_BUREAU.exe','RETABLIR_BARRE_WINDOWS.exe') {
    if (-not (Test-Path (Join-Path $native $f))) { throw "Composant natif manquant apres compilation : $f" }
}
) { Set-Item -Path "env:$($Matches[1])" -Value $Matches[2] }
        }
    } finally { Remove-Item $probe -ErrorAction SilentlyContinue }
}
if (-not (Get-Command cmake.exe -ErrorAction SilentlyContinue)) {
    throw 'CMake was not found. Install the C++ CMake tools component in Visual Studio Build Tools.'
}

if ($InitializeOnly) {
    Write-Host 'MSVC/CMake environment initialized.' -ForegroundColor Green
    return
}

foreach ($s in 'build-backdrop','build-process-audio','build-rescue','build-taskbar-rescue') {
    Write-Host "-> $s" -ForegroundColor Cyan
    & (Join-Path $backend "$s.cmd")
    if ($LASTEXITCODE -ne 0) { throw "Native build failed: $s" }
}
foreach ($f in 'GlassBackdrop.dll','SECOURS_BUREAU.exe','RETABLIR_BARRE_WINDOWS.exe') {
    $src = Join-Path $backend $f
    if (Test-Path $src) { Move-Item $src $native -Force }
}
foreach ($f in 'GlassBackdrop.dll','ProcessAudio.dll','SECOURS_BUREAU.exe','RETABLIR_BARRE_WINDOWS.exe') {
    if (-not (Test-Path (Join-Path $native $f))) { throw "Composant natif manquant apres compilation : $f" }
}
