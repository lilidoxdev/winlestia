# Compile les composants natifs (MSVC) dans src\backend\native et build\. Source unique pour build.ps1, Deploy-Local et la CI.
# Seuls ceux dont les sources ont change sont recompiles. Reutilise les build-*.cmd.
# Sans cl.exe dans le PATH, charge l'environnement via vswhere.
param([switch]$QtOnly)
$ErrorActionPreference = 'Stop'
$root    = Split-Path $PSScriptRoot -Parent
. (Join-Path $root 'installer\Stage.ps1')
$backend = Join-Path $root 'src\backend'
$native  = Join-Path $backend 'native'
New-Item -ItemType Directory -Force -Path $native | Out-Null

if (-not (Get-Command cl.exe -ErrorAction SilentlyContinue)) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $vs = if (Test-Path $vswhere) { & $vswhere -latest -products * `
        -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath }
    if ($vs) {
        $vcvars = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
        # Un .cmd temporaire évite les différences de guillemets entre Windows PowerShell et pwsh 7.
        $probe = Join-Path ([IO.Path]::GetTempPath()) "vcvars-$PID.cmd"
        Set-Content -Path $probe -Encoding ascii -Value "@call `"$vcvars`" >nul`r`n@set"
        try {
            & $probe | ForEach-Object {
                if ($_ -match '^([^=]+)=(.*)$') { Set-Item -Path "env:$($Matches[1])" -Value $Matches[2] }
            }
        } finally { Remove-Item $probe -ErrorAction SilentlyContinue }
    }
}

# Script, source, binaire, produit hors de native\ (puis deplace).
$backendNatives = @(
    @('build-backdrop', 'GlassBackdrop.cpp', 'GlassBackdrop.dll', $true),
    @('build-process-audio', 'ProcessAudio.cpp', 'ProcessAudio.dll', $false),
    @('build-rescue', 'Secours.cpp', 'SECOURS_BUREAU.exe', $true),
    @('build-taskbar-rescue', 'TaskbarRescue.cpp', 'RETABLIR_BARRE_WINDOWS.exe', $true))
foreach ($n in $backendNatives) {
    $script = Join-Path $backend "$($n[0]).cmd"
    $source = Join-Path $backend $n[1]
    $output = Join-Path $native $n[2]
    if (-not $QtOnly) {
        $raw = if ($n[3]) { Join-Path $backend $n[2] }
        Update-Native $script $source $output $raw
    } elseif ((Test-Path -LiteralPath $output) -and -not (Test-NativeCurrent $script $source $output)) {
        Write-Warning "$($n[2]) ne correspond pas a ses sources actuelles (mode -CI : non recompile)."
    }
}
$qt = Join-Path $root 'src\native\qtglass'
Update-Native (Join-Path $qt 'build-qt-glass.cmd') (Join-Path $qt 'QtGlassBackdrop.cpp') (Join-Path $root 'build\QtGlassBackdrop.dll')
