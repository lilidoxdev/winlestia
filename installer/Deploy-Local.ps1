# Winlestia - deploiement local du build vers une copie installee (sans release, sans commit).
# Prepare et valide tout pendant que l'application tourne, sauvegarde, ferme, copie, relance, verifie.
# En cas d'echec apres la fermeture, la version precedente est restauree. -Simuler : ne touche pas a l'installation.
# -Restaurer : reprend un deploiement interrompu (fenetre fermee, processus tue) a partir de sa sauvegarde en attente.
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\Winlestia'),
    [string]$BackupTag = 'visual-unify',
    [string]$Python,
    [switch]$NoStart,
    [switch]$Simuler,
    [switch]$Restaurer,
    [string]$Sauvegarde
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'Stage.ps1')
. (Join-Path $PSScriptRoot 'Deploy-Core.ps1')

$InstallDir = [IO.Path]::GetFullPath($InstallDir).TrimEnd('\')
if (-not $Python) { $Python = Join-Path $InstallDir 'Caelestia-Windows\.venv\Scripts\python.exe' }
$stageRoot = Join-Path $root 'build\deploy-staging'
$stage = Join-Path $stageRoot 'payload'
$backup = Join-Path $root "build\backups\$BackupTag-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
$data = if ($env:WINLESTIA_DATA_DIR) { $env:WINLESTIA_DATA_DIR } else { Join-Path $env:LOCALAPPDATA 'Panneaux' }
$log = Join-Path $data 'Caelestia\frontend.log'
$backupRoot = Join-Path $root 'build\backups'
if ($Restaurer -and $Simuler) { throw '-Restaurer et -Simuler sont incompatibles.' }

# La tache planifiee demarre une installation precise : refuser avant toute fermeture si ce n'est pas celle-ci.
if (-not $NoStart -and -not $Simuler) {
    $task = (schtasks /query /tn WinlestiaShell /xml | Out-String)
    if ($LASTEXITCODE -ne 0 -or $task -notmatch [regex]::Escape("$InstallDir\")) {
        throw "La tache WinlestiaShell ne demarre pas $InstallDir : utiliser -NoStart."
    }
}

$build = {
    # Composants natifs d'abord : le publish du backend copie ProcessAudio.dll.
    & (Join-Path $root 'tools\build-native.ps1')
    if (Test-Path $stageRoot) { Remove-Item -LiteralPath $stageRoot -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    $glass = Join-Path $stage 'Glass-v5'
    Publish-Winlestia $root $glass (Join-Path $stageRoot 'Files')
    Copy-BackendExtras $root $glass
    Write-Host '-> Frontend, Winjets inclus et terminal' -ForegroundColor Cyan
    Copy-Frontend $root (Join-Path $stage 'Caelestia-Windows') @('tests', '.pytest_cache')
    Copy-BuiltinWinjets $root (Join-Path $stage 'Winjets\builtin')
    $terminal = Join-Path $stage 'Winlestia-Terminal'
    Copy-Terminal $root $terminal
    Expand-TerminalPlaceholders $terminal (Join-Path $InstallDir 'Winlestia-Terminal')
    Remove-StageLeaks $stage -Recurse
}
$validate = {
    Test-StageFiles $stage
    Test-StageQml $stage $Python
}
# Toujours la copie du depot : celle de l'installation peut etre anterieure aux correctifs.
$close = { & (Join-Path $PSScriptRoot 'Close-Winlestia.ps1') -AppRoot $InstallDir }
$actions = @{
    Close = $close
    Start = { Start-Winlestia $log }
    Verify = { param($Mark, $Restoring) Test-Winlestia $InstallDir $log $Mark -Restoring:([bool]$Restoring) }
    Fallback = { Start-WinlestiaDirect $InstallDir $log }
}

try {
    if ($Restaurer) {
        Invoke-Restoration -InstallDir $InstallDir -BackupRoot $backupRoot -BackupDir $Sauvegarde -NoStart:$NoStart @actions
    } else {
        Invoke-Deployment -InstallDir $InstallDir -Stage $stage -BackupDir $backup -Build $build -Validate $validate @actions `
            -CheckLog { Assert-ShellLog $InstallDir $log } `
            -ExplorerManifest (Join-Path $env:LOCALAPPDATA 'Winlestia\Explorer\manifest.json') `
            -ReportFile $(if ($Simuler) { Join-Path $root 'build\deploy-plan.txt' }) -NoStart:$NoStart -Simuler:$Simuler
    }
} catch {
    Write-Host "ERREUR : $_" -ForegroundColor Red
    exit 1
}
Write-Host 'Termine.'
exit 0
