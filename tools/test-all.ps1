# Lance toutes les vérifications hors écran : pytest, dotnet test, les scripts src/frontend/tests/check_*.py,
# puis installer/Test-Deploy.ps1.
# Chaque étape s'exécute même si la précédente échoue. Sorties complètes dans build/test-logs ; seule la fin des étapes
# en échec est affichée. Code de sortie : 0 si tout passe, 1 sinon.
#   powershell -ExecutionPolicy Bypass -File tools\test-all.ps1 [-Python C:\...\python.exe]
#
# Scripts check_* exclus (jamais lancés ici) :
#   check_bridge.py          parle au tube du vrai backend (PanneauxCaelestia) et modifie ses réglages ; exige un backend de test isolé.
#   check_dock_lifecycle.py  Bridge hors mode aperçu, visibilité de vraies fenêtres Win32 (rendu d3d11) : exige le vrai écran.
param(
    [string]$Python,
    [int]$TimeoutSeconds = 600
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$logs = Join-Path $root 'build\test-logs'
New-Item -ItemType Directory -Force -Path $logs | Out-Null

# Sans -Python : un Python déjà équipé, sinon un venv de test dédié sous build\ (ignoré par git), créé à partir des
# dépendances du frontend. Rien n'est installé dans un Python global.
$imports = 'import PySide6, pytest, jsonschema, material_color_utilities, numpy, PIL'

function Test-Python([string]$Exe) {
    if (-not $Exe -or -not (Get-Command $Exe -ErrorAction SilentlyContinue)) { return $false }
    $ErrorActionPreference = 'Continue'
    & $Exe -c $imports 2>$null
    return $LASTEXITCODE -eq 0
}

function Get-TestVenvPython {
    $venv = Join-Path $root 'build\test-venv'
    $exe = Join-Path $venv 'Scripts\python.exe'
    $requirements = Join-Path $root 'src\frontend\requirements.txt'
    $stamp = Join-Path $venv 'requirements.sha256'
    $hash = (Get-FileHash -Path $requirements -Algorithm SHA256).Hash
    if ((Test-Path $stamp) -and (Get-Content $stamp) -eq $hash -and (Test-Python $exe)) { return $exe }

    # numpy épinglé exige Python 3.12, la version de la CI et du runtime embarqué.
    $base = "$env:LOCALAPPDATA\Programs\Python\Python312\python.exe", "$env:ProgramFiles\Python312\python.exe" |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    $ErrorActionPreference = 'Continue'
    if (-not $base -and (Get-Command py -ErrorAction SilentlyContinue)) {
        $base = & py -3.12 -c 'import sys; print(sys.executable)'
        2>$null }
    if (-not $base) { Write-Host 'Python 3.12 introuvable pour créer le venv de test ; préciser -Python.'; exit 1 }
    $log = Join-Path $logs 'venv.log'
    Write-Host "Création du venv de test : $venv (journal : $log)"
    & $base -m venv --clear $venv *> $log
    if ($LASTEXITCODE -eq 0) {
        & $exe -m pip install --require-virtualenv --disable-pip-version-check -r $requirements pytest jsonschema *>> $log
    }
    if ($LASTEXITCODE -ne 0) {
        Get-Content -Path $log -Tail 15 | Write-Host
        Write-Host 'Échec de la création du venv de test.'
        exit 1
    }
    Set-Content -Path $stamp -Value $hash
    return $exe
}

if (-not $Python) {
    $Python = $env:WINLESTIA_PYTHON, 'python', "$env:LOCALAPPDATA\Programs\Python\Python312\python.exe",
        "$env:LOCALAPPDATA\Programs\Python\Python311\python.exe" | Where-Object { Test-Python $_ } | Select-Object -First 1
    if (-not $Python) { $Python = Get-TestVenvPython }
}
Write-Host "Python : $Python"

$results = @()

function Invoke-Step([string]$Name, [string]$Exe, [string[]]$Arguments) {
    $log = Join-Path $logs "$Name.log"
    $errorLog = Join-Path $logs "$Name.err.log"
    Write-Host "== $Name"
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $code = -1
    try {
        $quoted = ($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
        $process = Start-Process -FilePath $Exe -ArgumentList $quoted -WorkingDirectory $root -NoNewWindow -PassThru `
            -RedirectStandardOutput $log -RedirectStandardError $errorLog
        $null = $process.Handle  # sans cela, PowerShell 5.1 perd le code de sortie
        if ($process.WaitForExit($TimeoutSeconds * 1000)) {
            $code = $process.ExitCode
        } else {
            & taskkill.exe /T /F /PID $process.Id | Out-Null
            $process.WaitForExit()  # libère les journaux redirigés
            Add-Content -Path $errorLog -Value "Arrêt après $TimeoutSeconds s."
        }
    } catch {
        Set-Content -Path $errorLog -Value $_.Exception.Message -Encoding UTF8
    }
    $watch.Stop()
    if ($code -ne 0) {
        Write-Host "-- échec (code $code), fin de la sortie ; journal complet : $log"
        foreach ($file in @($log, $errorLog)) {
            if (Test-Path $file) {
                Get-Content -Path $file -Tail 15 -Encoding UTF8 | ForEach-Object {
                    if ($_.Length -gt 300) { $_.Substring(0, 300) + ' [...]' } else { $_ }
                } | Write-Host
            }
        }
    }
    $script:results += [pscustomobject]@{
        Etape    = $Name
        Resultat = if ($code -eq 0) { 'OK' } else { 'ECHEC' }
        Secondes = [math]::Round($watch.Elapsed.TotalSeconds, 1)
    }
}

$saved = @{}
foreach ($name in 'QT_QPA_PLATFORM', 'PYTHONIOENCODING', 'ESPACE_ICONS') { $saved[$name] = [Environment]::GetEnvironmentVariable($name) }
try {
    $env:QT_QPA_PLATFORM = 'offscreen'
    $env:PYTHONIOENCODING = 'utf-8'
    $env:ESPACE_ICONS = Join-Path $logs 'espace\icons'

    Invoke-Step 'pytest' $Python @('-m', 'pytest', '-q')
    Invoke-Step 'dotnet' 'dotnet' @('test', 'tests/Winlestia.Tests', '-c', 'Release', '--filter', 'Category!=Desktop')

    foreach ($script in 'launcher_calc', 'link_widget', 'settings_ui', 'theme_editor', 'social_rail', 'bookmarks_rail',
        'dock_hide_clip', 'dock_preview', 'fullscreen_hide', 'espace') {
        $arguments = @("src/frontend/tests/check_$script.py")
        if ($script -in 'dock_hide_clip', 'dock_preview', 'fullscreen_hide', 'espace') { $arguments += Join-Path $logs $script }
        Invoke-Step "check_$script" $Python $arguments
    }

    # Déploiement local sur de fausses installations sous TEMP : rien de réel n'est lancé ni arrêté.
    Invoke-Step 'deploy' 'powershell.exe' @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', 'installer/Test-Deploy.ps1')
} finally {
    foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
}

$results | Format-Table -AutoSize | Out-String | Write-Host
$failed = @($results | Where-Object Resultat -ne 'OK').Count
Write-Host "$($results.Count - $failed)/$($results.Count) étapes réussies. Journaux : $logs"
if ($failed) { exit 1 }
exit 0
