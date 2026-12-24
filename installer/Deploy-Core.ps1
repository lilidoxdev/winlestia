# Logique du déploiement local (validation, plan, sauvegarde, copie, retour arrière). À charger par « . ».
# Les actions qui touchent au bureau (fermer, démarrer, vérifier) sont fournies par l'appelant : les tests en injectent de fausses.

$ManifestName = 'deploy-manifest.txt'
$ManagedDirs = @('Glass-v5', 'Caelestia-Windows', 'Winjets\builtin', 'Winlestia-Terminal')
$RequiredFiles = @(
    'Glass-v5\Winlestia.exe', 'Glass-v5\Winlestia.Files.exe', 'Glass-v5\cli\winlestia.exe', 'Glass-v5\Sensors\Winlestia.Sensors.exe',
    'Glass-v5\Inventory.ps1', 'Glass-v5\GlassBackdrop.dll', 'Glass-v5\ProcessAudio.dll', 'Glass-v5\SECOURS_BUREAU.exe',
    'Glass-v5\RETABLIR_BARRE_WINDOWS.exe', 'Caelestia-Windows\frontend.py', 'Caelestia-Windows\app_main.py',
    'Caelestia-Windows\qml\Main.qml', 'Caelestia-Windows\QtGlassBackdrop.dll', 'Winlestia-Terminal\install.py')

# Fichiers d'exécution ou personnels : jamais supprimés.
function Test-Protected([string]$Rel) {
    $name = Split-Path $Rel -Leaf
    $Rel -match '(^|\\)(\.venv|__pycache__|\.pytest_cache|wallpapers)(\\|$)' -or
    $Rel -match '^(Glass-v5\\lyrics|(Winlestia-Terminal|Caelestia-Windows)\\validation[^\\]*)\\' -or
    $Rel -match '^Winlestia-Terminal\\(backups|clink-download)\\' -or
    $Rel -match '^Winlestia-Terminal\\(palette\.(json|colors)|install-result\.json)$' -or
    $name -like '*.log' -or $name -like 'unins000.*' -or $name -like 'catalog.json*' -or $name -like 'preferences-glass.json*' -or
    $name -in 'caelestia.enabled', 'clink_settings', 'taskbar-session.json', 'taskbar-state.json', $ManifestName
}

function Get-RelativeFiles([string]$Base, [string]$Sub = '') {
    $top = (Get-Item -LiteralPath $Base).FullName.TrimEnd('\')
    $dir = if ($Sub) { Join-Path $top $Sub } else { $top }
    if (Test-Path -LiteralPath $dir) {
        Get-ChildItem -LiteralPath $dir -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($top.Length + 1) }
    }
}

function Get-Sha([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }

function Invoke-WithRetry([scriptblock]$Action) {
    for ($try = 1; ; $try++) {
        try { & $Action; return }
        catch { if ($try -ge 3) { throw }; Start-Sleep -Seconds 1 }
    }
}

# Reproduit la substitution faite par install.py : sans elle, recopier le terminal casserait une intégration active.
function Expand-TerminalPlaceholders([string]$StageTerminal, [string]$InstallTerminal) {
    if (-not (Test-Path -LiteralPath (Join-Path $InstallTerminal 'install-result.json'))) { return }
    foreach ($f in Get-ChildItem -LiteralPath $StageTerminal -Recurse -File | Where-Object { $_.Extension -in '.ps1', '.lua', '.cmd' }) {
        $quoted = if ($f.Extension -eq '.ps1') { $InstallTerminal.Replace("'", "''") } else { $InstallTerminal }
        $text = [IO.File]::ReadAllText($f.FullName).Replace('__WINLESTIA_TERMINAL_FWD__', $InstallTerminal.Replace('\', '/'))
        $text = $text.Replace('__WINLESTIA_TERMINAL__', $quoted).Replace("`r`n", "`n").Replace("`n", "`r`n")
        [IO.File]::WriteAllText($f.FullName, $text, (New-Object Text.UTF8Encoding ($f.Extension -eq '.ps1')))
    }
}

function Test-StageFiles([string]$Stage) {
    $bad = @($RequiredFiles | Where-Object {
        $p = Join-Path $Stage $_
        -not (Test-Path -LiteralPath $p) -or (Get-Item -LiteralPath $p).Length -eq 0
    })
    if (-not (Get-ChildItem (Join-Path $Stage 'Winjets\builtin') -Recurse -Filter widget.json -ErrorAction SilentlyContinue)) {
        $bad += 'Winjets\builtin\*\widget.json'
    }
    if ($bad) { throw "Préparation incomplète (absent ou vide) : $($bad -join ', ')" }
}

# Compile (sans instancier) Main.qml et ses dépendances depuis la préparation, avec le Python embarqué et hors écran.
function Test-StageQml([string]$Stage, [string]$Python) {
    if (-not (Test-Path -LiteralPath $Python)) { throw "Python embarqué introuvable : $Python (paramètre -Python)." }
    $work = Join-Path ([IO.Path]::GetTempPath()) "wl-qml-$PID-$(Get-Random)"
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    $probe = Join-Path $work 'probe.py'
    Set-Content -LiteralPath $probe -Encoding UTF8 -Value @'
import os, sys
from PySide6.QtCore import QUrl
from PySide6.QtWidgets import QApplication
from PySide6.QtQml import QQmlComponent, QQmlEngine
front = sys.argv[1]
qml = os.path.join(front, 'qml')
app = QApplication(sys.argv[:1])
# Le ._pth embarqué ajoute le frontend installé à sys.path : l'écarter pour n'importer que la préparation.
sys.path = [front] + [p for p in sys.path if not os.path.isfile(os.path.join(p, 'frontend.py'))]
import frontend  # enregistre les types QML fournis par Python (Winlestia.Capture...)
engine = QQmlEngine()
engine.addImportPath(qml)
component = QQmlComponent(engine, QUrl.fromLocalFile(os.path.join(qml, 'Main.qml')))
if not component.isReady():
    print('\n'.join(e.toString() for e in component.errors()) or 'Main.qml not ready')
    sys.exit(1)
'@
    $vars = @{ QT_QPA_PLATFORM = 'offscreen'; WINLESTIA_DATA_DIR = $work; QML_DISABLE_DISK_CACHE = '1' }
    $saved = @{}
    foreach ($k in $vars.Keys) { $saved[$k] = [Environment]::GetEnvironmentVariable($k); Set-Item "env:$k" $vars[$k] }
    try {
        $ErrorActionPreference = 'Continue'
        $out = & $Python -B $probe (Join-Path $Stage 'Caelestia-Windows') 2>&1 | ForEach-Object { "$_" }
        $code = $LASTEXITCODE
    } finally {
        foreach ($k in $vars.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k]) }
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
    if ($code -ne 0) { throw "Le QML préparé ne se charge pas :`n$(($out | Select-Object -Last 8) -join "`n")" }
}

# Écrit le manifeste dans la préparation puis compare : Add / Change / Remove, et candidats si aucun manifeste précédent.
function Get-DeployPlan([string]$Stage, [string]$InstallDir) {
    $manifest = Join-Path $Stage $ManifestName
    Remove-Item -LiteralPath $manifest -Force -ErrorAction SilentlyContinue
    $files = @(Get-RelativeFiles $Stage | Sort-Object)
    [IO.File]::WriteAllLines($manifest, [string[]]$files, (New-Object Text.UTF8Encoding $false))
    $items = New-Object Collections.ArrayList
    foreach ($rel in $files + $ManifestName) {
        $target = Join-Path $InstallDir $rel
        $op = $null
        if (-not (Test-Path -LiteralPath $target)) { $op = 'Add' }
        elseif ((Split-Path $rel -Leaf) -in 'caelestia.enabled', 'clink_settings') { }  # réglage existant conservé
        elseif ((Get-Sha (Join-Path $Stage $rel)) -ne (Get-Sha $target)) { $op = 'Change' }
        if ($op) { [void]$items.Add([pscustomobject]@{ Op = $op; Rel = $rel }) }
    }
    $new = @{}
    foreach ($rel in $files) { $new[$rel] = $true }
    $candidates = @()
    $previous = Join-Path $InstallDir $ManifestName
    if (Test-Path -LiteralPath $previous) {
        foreach ($rel in [IO.File]::ReadAllLines($previous)) {
            $managed = $rel -and $rel -notmatch '(^|\\)\.\.(\\|$)|/|:' -and
                @($ManagedDirs | Where-Object { $rel.StartsWith("$_\", [StringComparison]::OrdinalIgnoreCase) }).Count
            if ($managed -and -not $new[$rel] -and -not (Test-Protected $rel) -and (Test-Path -LiteralPath (Join-Path $InstallDir $rel))) {
                [void]$items.Add([pscustomobject]@{ Op = 'Remove'; Rel = $rel })
            }
        }
    } elseif (Test-Path -LiteralPath $InstallDir) {
        $candidates = @(foreach ($dir in $ManagedDirs) {
            Get-RelativeFiles $InstallDir $dir | Where-Object { -not $new[$_] -and -not (Test-Protected $_) }
        })
    }
    [pscustomobject]@{ Items = @($items); Candidates = $candidates }
}

function Show-DeployPlan($Plan, [string]$ReportFile) {
    foreach ($op in 'Add', 'Change', 'Remove') {
        $of = @($Plan.Items | Where-Object Op -eq $op)
        $detail = ($of | Group-Object { $_.Rel.Split('\')[0] } | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ', '
        $label = @{ Add = 'À ajouter'; Change = 'À modifier'; Remove = 'À retirer' }[$op]
        Write-Host "   $label : $($of.Count)  $detail"
    }
    if ($Plan.Candidates.Count) {
        Write-Host "   Sans manifeste précédent, rien n'est retiré. Candidats obsolètes : $($Plan.Candidates.Count)"
        $Plan.Candidates | Select-Object -First 20 | ForEach-Object { Write-Host "     $_" }
    }
    if ($ReportFile) {
        $lines = @($Plan.Items | ForEach-Object { "$($_.Op)`t$($_.Rel)" }) + @($Plan.Candidates | ForEach-Object { "Candidate`t$_" })
        [IO.File]::WriteAllLines($ReportFile, [string[]]$lines)
        Write-Host "   Liste complète : $ReportFile"
    }
}

function Backup-Install($Plan, [string]$InstallDir, [string]$BackupDir, [string]$ExplorerManifest) {
    New-Item -ItemType Directory -Force -Path $BackupDir | Out-Null
    $nested = @($Plan.Items | Where-Object { $_.Rel.Contains('\') } | ForEach-Object { $_.Rel.Split('\')[0] } | Sort-Object -Unique)
    foreach ($top in $nested) {
        $source = Join-Path $InstallDir $top
        if (-not (Test-Path -LiteralPath $source)) { continue }
        robocopy $source (Join-Path $BackupDir $top) /E /R:2 /W:1 /XJ /NFL /NDL /NJH /NJS /NP /XD '.venv' | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "Sauvegarde de $top échouée (robocopy $LASTEXITCODE). Installation intacte." }
        $global:LASTEXITCODE = 0
    }
    foreach ($item in $Plan.Items | Where-Object Op -ne 'Add') {
        $saved = Join-Path $BackupDir $item.Rel
        if (-not $item.Rel.Contains('\')) { Copy-Item -LiteralPath (Join-Path $InstallDir $item.Rel) -Destination $saved -Force }
        if (-not (Test-Path -LiteralPath $saved) -or (Get-Sha $saved) -ne (Get-Sha (Join-Path $InstallDir $item.Rel))) {
            throw "Sauvegarde incomplète : $($item.Rel). Installation intacte."
        }
    }
    if ($ExplorerManifest -and (Test-Path -LiteralPath $ExplorerManifest)) {
        Copy-Item -LiteralPath $ExplorerManifest -Destination (Join-Path $BackupDir 'manifest.json') -Force
    }
}

# Vérifie avant la première écriture qu'aucun fichier à toucher n'est tenu par un autre programme.
function Test-Unlocked($Plan, [string]$InstallDir) {
    foreach ($item in $Plan.Items | Where-Object Op -ne 'Add') {
        $path = Join-Path $InstallDir $item.Rel
        try { Invoke-WithRetry { [IO.File]::Open($path, 'Open', 'ReadWrite', 'None').Dispose() } }
        catch { throw "Fichier verrouillé : $($item.Rel)" }
    }
}

function Install-Plan($Plan, [string]$Stage, [string]$InstallDir, [scriptblock]$CopyFile) {
    foreach ($item in $Plan.Items) {
        $target = Join-Path $InstallDir $item.Rel
        if ($item.Op -eq 'Remove') { Invoke-WithRetry { Remove-Item -LiteralPath $target -Force }; continue }
        New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
        Invoke-WithRetry { & $CopyFile (Join-Path $Stage $item.Rel) $target }
    }
}

# Remet les seuls fichiers du plan : les fichiers d'exécution et personnels ne sont pas touchés. Retourne les échecs.
function Restore-Plan($Plan, [string]$InstallDir, [string]$BackupDir, [string[]]$NewDirs) {
    $failed = @()
    foreach ($item in $Plan.Items) {
        try {
            $target = Join-Path $InstallDir $item.Rel
            if ($item.Op -eq 'Add') {
                if (Test-Path -LiteralPath $target) { Invoke-WithRetry { Remove-Item -LiteralPath $target -Force } }
                continue
            }
            $saved = Join-Path $BackupDir $item.Rel
            if ((Test-Path -LiteralPath $target) -and (Get-Sha $target) -eq (Get-Sha $saved)) { continue }
            New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
            Invoke-WithRetry { Copy-Item -LiteralPath $saved -Destination $target -Force }
        } catch { $failed += "$($item.Rel) : $($_.Exception.Message)" }
    }
    foreach ($dir in $NewDirs | Sort-Object Length -Descending) {
        try {
            if ((Test-Path -LiteralPath $dir) -and -not (Get-ChildItem -LiteralPath $dir -Force)) {
                Remove-Item -LiteralPath $dir -Force
            }
        } catch { $failed += "dossier $dir : $($_.Exception.Message)" }
    }
    $failed
}

# Fichiers qui ne sont pas dans l'état voulu : identiques à la référence (préparation ou sauvegarde), ou absents.
# Après une restauration, la référence est l'empreinte notée dans le marqueur et non la sauvegarde relue.
function Test-PlanState($Plan, [string]$InstallDir, [string]$Reference, [switch]$Restored) {
    $absent = if ($Restored) { 'Add' } else { 'Remove' }
    foreach ($item in $Plan.Items) {
        try {
            $target = Join-Path $InstallDir $item.Rel
            $ok = if ($item.Op -eq $absent) { -not (Test-Path -LiteralPath $target) }
                  elseif ($Restored) { (Get-Sha $target) -eq $item.Sha }
                  else { (Get-Sha $target) -eq (Get-Sha (Join-Path $Reference $item.Rel)) }
            if (-not $ok) { $item.Rel }
        } catch { $item.Rel }
    }
}

# Le marqueur « pending.json » est écrit en entier avant la fermeture : si PowerShell est tué ensuite, il reste.
function Write-Marker([string]$BackupDir, [string]$InstallDir, $Plan, [string[]]$NewDirs) {
    foreach ($item in $Plan.Items | Where-Object Op -ne 'Add') {
        $item | Add-Member -NotePropertyName Sha -NotePropertyValue (Get-Sha (Join-Path $BackupDir $item.Rel)) -Force
    }
    $data = @{ InstallDir = $InstallDir; Items = @($Plan.Items); NewDirs = @($NewDirs) }
    $bytes = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json $data -Depth 4))
    $final = Join-Path $BackupDir 'pending.json'
    $stream = [IO.File]::Create("$final.tmp")
    try { $stream.Write($bytes, 0, $bytes.Length); $stream.Flush($true) } finally { $stream.Dispose() }
    [IO.File]::Move("$final.tmp", $final)
}

function Complete-Marker([string]$BackupDir) {
    try { Move-Item -LiteralPath (Join-Path $BackupDir 'pending.json') -Destination (Join-Path $BackupDir 'finished.json') -Force }
    catch { Write-Warning "Marqueur non clos dans $BackupDir : $_" }
}

function Read-Marker([string]$BackupDir) {
    $text = [IO.File]::ReadAllText((Join-Path $BackupDir 'pending.json'), [Text.Encoding]::UTF8)
    ConvertFrom-Json $text
}

# Avant de fermer quoi que ce soit : chaque fichier à remettre doit être intact dans la sauvegarde.
function Test-BackupIntact($Plan, [string]$BackupDir) {
    $needed = @($Plan.Items | Where-Object Op -ne 'Add')
    if ($needed | Where-Object { -not $_.Sha }) {
        throw "Marqueur sans empreintes : restauration automatique refusée, rien n'a été fermé. Comparer à la main avec $BackupDir."
    }
    $bad = @(foreach ($item in $needed) {
        $saved = Join-Path $BackupDir $item.Rel
        if (-not (Test-Path -LiteralPath $saved) -or (Get-Sha $saved) -ne $item.Sha) { $item.Rel }
    })
    if ($bad) { throw "Sauvegarde abîmée, rien n'a été fermé. Fichiers manquants ou modifiés dans $BackupDir : $($bad -join ', ')" }
}

function Test-SamePath([string]$A, [string]$B) { $A.TrimEnd('\') -ieq $B.TrimEnd('\') }

# Sauvegarde en attente la plus récente pour cette installation.
function Find-PendingBackup([string]$BackupRoot, [string]$InstallDir) {
    if (-not (Test-Path -LiteralPath $BackupRoot)) { return }
    Get-ChildItem -LiteralPath $BackupRoot -Directory | Where-Object {
        $marker = Join-Path $_.FullName 'pending.json'
        (Test-Path -LiteralPath $marker) -and (Test-SamePath (Read-Marker $_.FullName).InstallDir $InstallDir)
    } | Sort-Object { (Get-Item -LiteralPath (Join-Path $_.FullName 'pending.json')).LastWriteTimeUtc } |
        Select-Object -Last 1 -ExpandProperty FullName
}

function Get-RecoveryCommand([string]$InstallDir, [string]$BackupDir, [switch]$NoStart) {
    $script = Join-Path $PSScriptRoot 'Deploy-Local.ps1'
    $command = "powershell -NoProfile -ExecutionPolicy Bypass -File `"$script`" -Restaurer " +
        "-InstallDir `"$InstallDir`" -Sauvegarde `"$BackupDir`""
    if ($NoStart) { "$command -NoStart" } else { $command }
}

# Redémarre et vérifie ; si la voie normale échoue, lance l'exécutable directement : ne pas laisser sans shell.
function Restart-Winlestia([scriptblock]$Start, [scriptblock]$Verify, [scriptblock]$Fallback) {
    # Second argument de Verify : retour arrière, où un journal illisible ne vaut qu'un avertissement.
    try { $mark = & $Start; & $Verify $mark $true; return }
    catch { $first = "$_" }
    if (-not $Fallback) { return "redémarrage : $first" }
    Write-Host "-> Démarrage par la tâche impossible ($first), lancement direct." -ForegroundColor Yellow
    try { $mark = & $Fallback; & $Verify $mark $true }
    catch { "redémarrage : $first ; lancement direct : $_" }
}

function Get-WayOut([string]$InstallDir, [string]$BackupDir) {
    "Fichiers restaurés, mais le redémarrage n'est pas vérifié. Pour clore la reprise sans redémarrer (ferme Winlestia " +
        "de cette installation, à relancer ensuite à la main) :`n$(Get-RecoveryCommand $InstallDir $BackupDir -NoStart)`n"
}

# Aucune erreur d'une étape ne doit empêcher les suivantes, en particulier le redémarrage.
function Undo-Deployment {
    param($Plan, [string]$InstallDir, [string]$BackupDir, [string[]]$NewDirs,
        [scriptblock]$Close, [scriptblock]$Start, [scriptblock]$Verify, [scriptblock]$Fallback, [switch]$CloseFirst, [switch]$NoStart)
    $problems = @()
    if ($CloseFirst) { try { & $Close } catch { $problems += "fermeture : $_" } }
    try { $problems += @(Restore-Plan $Plan $InstallDir $BackupDir $NewDirs) } catch { $problems += "restauration : $_" }
    $wrong = @('état non vérifié')
    try { $wrong = @(Test-PlanState $Plan $InstallDir -Restored) } catch { $problems += "contrôle : $_" }
    $restart = $null
    if (-not $NoStart) {
        try { $restart = Restart-Winlestia $Start $Verify $Fallback } catch { $restart = "redémarrage : $_" }
        if ($restart) { $problems += $restart }
    }
    [pscustomobject]@{ Restored = (-not $wrong.Count); Verified = (-not $wrong.Count -and -not $restart); Problems = $problems }
}

# Reprise d'un déploiement interrompu, à partir de son marqueur.
function Invoke-Restoration {
    param([Parameter(Mandatory)][string]$InstallDir, [string]$BackupRoot, [string]$BackupDir,
        [scriptblock]$Close, [scriptblock]$Start, [scriptblock]$Verify, [scriptblock]$Fallback, [switch]$NoStart)
    $ErrorActionPreference = 'Stop'
    if (-not $BackupDir) { $BackupDir = Find-PendingBackup $BackupRoot $InstallDir }
    if (-not $BackupDir -or -not (Test-Path -LiteralPath (Join-Path $BackupDir 'pending.json'))) {
        throw "Aucune sauvegarde en attente pour $InstallDir."
    }
    $marker = Read-Marker $BackupDir
    if (-not (Test-SamePath $marker.InstallDir $InstallDir)) { throw "Cette sauvegarde concerne $($marker.InstallDir)." }
    $plan = [pscustomobject]@{ Items = @($marker.Items) }
    if ($plan.Items | Where-Object { $_.Rel -match '(^|\\)\.\.(\\|$)|:' }) { throw 'Marqueur invalide.' }
    Test-BackupIntact $plan $BackupDir
    Write-Host "-> Restauration depuis $BackupDir" -ForegroundColor Cyan
    $result = Undo-Deployment $plan $InstallDir $BackupDir @($marker.NewDirs | Where-Object { $_ }) `
        -Close $Close -Start $Start -Verify $Verify -Fallback $Fallback -CloseFirst -NoStart:$NoStart
    if ($result.Verified) { Complete-Marker $BackupDir }
    if (-not $result.Verified -or $result.Problems) {
        $way = if ($result.Restored -and -not $result.Verified) { "`n$(Get-WayOut $InstallDir $BackupDir)" }
        throw "Restauration incomplète : $($result.Problems -join ' | ')$way"
    }
    Write-Host '-> Version précédente restaurée.' -ForegroundColor Green
}

function Get-MissingDirs($Plan, [string]$InstallDir) {
    $base = $InstallDir.TrimEnd('\')
    $dirs = @{}
    foreach ($item in $Plan.Items | Where-Object Op -eq 'Add') {
        $dir = Split-Path (Join-Path $base $item.Rel) -Parent
        while ($dir.Length -gt $base.Length -and -not (Test-Path -LiteralPath $dir)) { $dirs[$dir] = $true; $dir = Split-Path $dir -Parent }
    }
    @($dirs.Keys)
}

# Ordre : préparer, valider, sauvegarder (application ouverte), puis fermer, copier, démarrer, vérifier.
function Invoke-Deployment {
    param(
        [Parameter(Mandatory)][string]$InstallDir, [Parameter(Mandatory)][string]$Stage, [Parameter(Mandatory)][string]$BackupDir,
        [Parameter(Mandatory)][scriptblock]$Build, [Parameter(Mandatory)][scriptblock]$Validate,
        [scriptblock]$Close, [scriptblock]$Start, [scriptblock]$Verify, [scriptblock]$Fallback,
        [scriptblock]$CopyFile = { param($From, $To) Copy-Item -LiteralPath $From -Destination $To -Force },
        [scriptblock]$CheckLog, [string]$ExplorerManifest, [string]$ReportFile, [switch]$NoStart, [switch]$Simuler
    )
    $ErrorActionPreference = 'Stop'
    $pending = Find-PendingBackup (Split-Path $BackupDir -Parent) $InstallDir
    if ($pending) {
        $message = "Un déploiement interrompu est en attente. Restaurer d'abord :`n$(Get-RecoveryCommand $InstallDir $pending)"
        if (-not $Simuler) { throw $message }
        Write-Warning $message
    }
    if (-not $Simuler -and (Test-Path -LiteralPath $BackupDir)) { throw "Le dossier de sauvegarde existe déjà : $BackupDir" }
    if ($CheckLog -and -not $NoStart) {
        try { & $CheckLog } catch { if (-not $Simuler) { throw }; Write-Warning "$_" }
    }
    & $Build
    Write-Host '-> Validation de la préparation' -ForegroundColor Cyan
    $invalid = $null
    try { & $Validate } catch { if (-not $Simuler) { throw }; $invalid = $_ }
    $plan = Get-DeployPlan $Stage $InstallDir
    Show-DeployPlan $plan $ReportFile
    if ($Simuler) {
        Write-Host '-> Simulation : installation non modifiée.' -ForegroundColor Yellow
        if ($invalid) { throw "Un déploiement réel serait refusé. $invalid" }
        return
    }
    if (-not $plan.Items.Count) { Write-Host '-> Installation déjà à jour.'; return }

    Write-Host '-> Sauvegarde' -ForegroundColor Cyan
    Backup-Install $plan $InstallDir $BackupDir $ExplorerManifest
    Write-Host "   $BackupDir"
    $newDirs = Get-MissingDirs $plan $InstallDir

    Write-Marker $BackupDir $InstallDir $plan $newDirs
    $recovery = Get-RecoveryCommand $InstallDir $BackupDir -NoStart:$NoStart
    Write-Host '-> Si cette fenêtre est fermée avant la fin, restaurer avec :' -ForegroundColor Yellow
    Write-Host "   $recovery"

    $done = $false
    $failure = $null
    try {
        Write-Host '-> Fermeture' -ForegroundColor Cyan
        & $Close
        Test-Unlocked $plan $InstallDir
        Write-Host '-> Copie' -ForegroundColor Cyan
        Install-Plan $plan $Stage $InstallDir $CopyFile
        $wrong = @(Test-PlanState $plan $InstallDir $Stage)
        if ($wrong) { throw "Copie non conforme : $($wrong -join ', ')" }
        if (-not $NoStart) {
            Write-Host '-> Démarrage et vérification' -ForegroundColor Cyan
            $mark = & $Start
            & $Verify $mark
        }
        $done = $true
        Complete-Marker $BackupDir
    } catch {
        $failure = $_
    } finally {
        # finally et non catch seul : un Ctrl+C entre la fermeture et la copie doit aussi rétablir le bureau.
        if (-not $done) {
            Write-Host "-> Échec, retour à la version précédente. $failure" -ForegroundColor Red
            $result = Undo-Deployment $plan $InstallDir $BackupDir $newDirs -Close $Close -Start $Start -Verify $Verify `
                -Fallback $Fallback -CloseFirst:(-not $NoStart) -NoStart:$NoStart
            if ($result.Verified) { Complete-Marker $BackupDir }
            $state = if (-not $result.Restored) { "RESTAURATION INCOMPLÈTE. Relancer :`n$recovery`n" }
                     elseif (-not $result.Verified) { Get-WayOut $InstallDir $BackupDir }
                     elseif ($NoStart) { 'Version précédente restaurée.' }
                     else { 'Version précédente restaurée et redémarrée.' }
            if ($result.Problems) { $state += " Problèmes : $($result.Problems -join ' | ')." }
            Write-Host "-> $state Sauvegarde : $BackupDir" -ForegroundColor Yellow
        }
    }
    if (-not $done) { throw "Déploiement échoué : $failure $state Sauvegarde : $BackupDir" }
}

# Démarre par le même point d'entrée que l'ouverture de session ; retourne la taille du journal avant démarrage.
function Start-Winlestia([string]$Log) {
    $mark = if (Test-Path -LiteralPath $Log) { (Get-Item -LiteralPath $Log).Length } else { 0 }
    schtasks /run /tn WinlestiaShell | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "La tâche planifiée WinlestiaShell n'a pas démarré (code $LASTEXITCODE)." }
    $mark
}

# Secours du retour arrière : même commande que l'action de la tâche WinlestiaShell. Le backend lance lui-même son
# gardien de la barre des tâches, quel que soit son lanceur.
function Start-WinlestiaDirect([string]$InstallDir, [string]$Log) {
    $mark = if (Test-Path -LiteralPath $Log) { (Get-Item -LiteralPath $Log).Length } else { 0 }
    $dir = Join-Path $InstallDir 'Glass-v5'
    if (-not (Get-InstallProcesses $InstallDir).Backend) {
        Start-Process -FilePath (Join-Path $dir 'Winlestia.exe') -ArgumentList '--qt-shell' -WorkingDirectory $dir
    }
    $mark
}

function Get-InstallProcesses([string]$InstallDir) {
    $base = [IO.Path]::GetFullPath($InstallDir).TrimEnd('\') + '\'
    $all = @(Get-CimInstance Win32_Process | Where-Object {
        $_.ExecutablePath -and $_.ExecutablePath.StartsWith($base, [StringComparison]::OrdinalIgnoreCase) })
    [pscustomobject]@{
        # Par chemin : cli\winlestia.exe porte le même nom que le backend.
        Backend = @($all | Where-Object ExecutablePath -in "$($base)Glass-v5\Winlestia.exe", "$($base)Glass-v5\Panneaux.Glass.exe" |
            ForEach-Object ProcessId)
        Frontend = @($all | Where-Object { $_.Name -in 'python.exe', 'pythonw.exe' -and $_.CommandLine -match 'frontend\.py' } |
            ForEach-Object ProcessId)
    }
}

function Read-LogFrom([string]$Path, [long]$Offset) {
    if (-not (Test-Path -LiteralPath $Path)) { return '' }
    $stream = [IO.File]::Open($Path, 'Open', 'Read', 'ReadWrite')
    try {
        [void]$stream.Seek([Math]::Min($Offset, $stream.Length), 'Begin')
        (New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8)).ReadToEnd()
    } finally { $stream.Dispose() }
}

# Le frontend archive son journal dans .1 puis le vide : un journal plus court que le repère a été renouvelé.
function Read-NewLog([string]$Log, [long]$Offset) {
    if ((Test-Path -LiteralPath $Log) -and (Get-Item -LiteralPath $Log).Length -ge $Offset) { return Read-LogFrom $Log $Offset }
    (Read-LogFrom "$Log.1" $Offset) + "`n" + (Read-LogFrom $Log 0)
}

# Ligne que le frontend écrit dès son lancement (partie ASCII seulement).
function Test-StartLine([string]$Text, [int[]]$ProcessIds) { $Text -match "frontend pid=($($ProcessIds -join '|'))\b" }

# Depuis une application empaquetée (MSIX), %LOCALAPPDATA% est virtualisé : on lirait une vieille copie privée du
# journal et la vérification ne verrait aucune erreur. À constater avant de fermer quoi que ce soit.
function Assert-ShellLog([string]$InstallDir, [string]$Log) {
    $frontends = @((Get-InstallProcesses $InstallDir).Frontend)
    if (-not $frontends) { return }
    if (Test-StartLine ((Read-LogFrom "$Log.1" 0) + "`n" + (Read-LogFrom $Log 0)) $frontends) { return }
    throw ("Le journal lu ($Log) n'est pas celui du shell en cours (démarrage du frontend pid $($frontends -join ', ') absent). " +
        'Lancer la commande depuis une fenêtre PowerShell normale. Rien n''a été fermé ni copié.')
}

function Get-NewQmlErrors([string]$Log, [long]$Offset) {
    $text = Read-NewLog $Log $Offset
    $text -split "`r?`n" | Where-Object { $_ -match 'failed to load component|module ".+" is not installed|Type .+ unavailable' }
}

function Test-Winlestia([string]$InstallDir, [string]$Log, [long]$Offset, [int]$Timeout = 30, [int]$Stable = 10,
    [switch]$Restoring) {
    $until = (Get-Date).AddSeconds($Timeout)
    do {
        Start-Sleep -Seconds 1
        $first = Get-InstallProcesses $InstallDir
    } while (-not ($first.Backend -and $first.Frontend) -and (Get-Date) -lt $until)
    if (-not ($first.Backend -and $first.Frontend)) { throw 'Backend ou frontend absent après le démarrage.' }
    do {
        $logged = Test-StartLine (Read-NewLog $Log $Offset) $first.Frontend
        if (-not $logged) { Start-Sleep -Milliseconds 500 }
    } while (-not $logged -and (Get-Date) -lt $until)
    if (-not $logged) {
        $message = "Démarrage du frontend (pid $($first.Frontend -join ', ')) absent de $Log : erreurs QML non vérifiables."
        if (-not $Restoring) { throw $message }
        Write-Warning $message
    }
    Start-Sleep -Seconds $Stable
    $second = Get-InstallProcesses $InstallDir
    foreach ($kind in 'Backend', 'Frontend') {
        if (-not @($first.$kind | Where-Object { $second.$kind -contains $_ })) { throw "$kind arrêté peu après le démarrage." }
    }
    $errors = @(Get-NewQmlErrors $Log $Offset)
    if ($errors) { throw "Erreur QML au démarrage : $($errors[-1])" }
}
