# Tests rapides du déploiement local : fausses installations et fausses préparations sous TEMP.
# Fermeture, démarrage et vérification sont injectés : rien de réel n'est lancé ni arrêté.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Stage.ps1')
. (Join-Path $PSScriptRoot 'Deploy-Core.ps1')
$work = Join-Path ([IO.Path]::GetTempPath()) "wl-deploytest-$PID-$(Get-Random)"
# Close-Winlestia.ps1 pose son marqueur dans le dossier de donnees : jamais le vrai pendant les essais.
$env:WINLESTIA_DATA_DIR = Join-Path $work 'donnees'
$script:failures = 0

function Assert([bool]$Condition, [string]$Message) {
    if ($Condition) { Write-Host "   ok   $Message" }
    else { Write-Host "   FAIL $Message" -ForegroundColor Red; $script:failures++ }
}

function Write-Files([string]$Base, [hashtable]$Files) {
    foreach ($rel in $Files.Keys) {
        $path = Join-Path $Base $rel
        New-Item -ItemType Directory -Force -Path (Split-Path $path -Parent) | Out-Null
        Set-Content -LiteralPath $path -Value $Files[$rel] -Encoding ASCII
    }
}

function Get-Snapshot([string]$Base) {
    $lines = @(Get-ChildItem -LiteralPath $Base -Recurse -Force | Sort-Object FullName | ForEach-Object {
        $rel = $_.FullName.Substring($Base.Length)
        if ($_.PSIsContainer) { "$rel\" } else { "$rel $(Get-Sha $_.FullName)" }
    })
    $lines -join "`n"
}

function New-Case([string]$Name) {
    Write-Host $Name -ForegroundColor Cyan
    $case = [pscustomobject]@{
        Install = Join-Path $work "$Name\install"; Stage = Join-Path $work "$Name\stage"; Backup = Join-Path $work "$Name\backup"
        Calls = New-Object Collections.ArrayList
    }
    Write-Files $case.Install @{
        'Glass-v5\app.dll' = 'v1'; 'Glass-v5\old.dll' = 'v1'; 'Glass-v5\catalog.json' = 'user'; 'Glass-v5\glass.log' = 'log'
        'Glass-v5\caelestia.enabled' = ''; 'Caelestia-Windows\frontend.py' = 'v1'; 'Caelestia-Windows\.venv\lib.py' = 'venv'
        'Winlestia-Terminal\clink-profile\clink.log' = 'log'; 'unins000.exe' = 'u'
    }
    Write-Files $case.Stage @{
        'Glass-v5\app.dll' = 'v2'; 'Glass-v5\new\extra.dll' = 'v2'; 'Glass-v5\caelestia.enabled' = 'x'
        'Caelestia-Windows\frontend.py' = 'v2'
    }
    $case
}

# Faux exécutable sans fenêtre : note ses arguments à côté de lui, puis attend (sauf --quit).
function New-Stub([string]$Path) {
    Add-Type -OutputType WindowsApplication -OutputAssembly $Path -TypeDefinition @'
using System; using System.IO; using System.Reflection; using System.Threading;
static class Stub {
    static void Main(string[] args) {
        File.AppendAllText(Assembly.GetExecutingAssembly().Location + ".calls", string.Join(" ", args) + "\n");
        if (args.Length > 0 && Array.IndexOf(args, "--quit") < 0) Thread.Sleep(90000);
    }
}
'@
}

function Start-Stub([string]$Path, [string]$Arguments) {
    $process = Start-Process -FilePath $Path -ArgumentList $Arguments -PassThru
    $script:stubs += $process
    $until = (Get-Date).AddSeconds(10)
    while (-not (Test-Path "$Path.calls") -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 100 }
    $process
}

function Invoke-Restore($Case, [hashtable]$Extra = @{}) {
    $calls = $Case.Calls
    $arguments = @{
        InstallDir = $Case.Install; BackupRoot = Split-Path $Case.Backup -Parent
        Close = { [void]$calls.Add('close') }.GetNewClosure()
        Start = { [void]$calls.Add('start'); 0 }.GetNewClosure()
        Verify = { [void]$calls.Add('verify') }.GetNewClosure()
    }
    foreach ($key in $Extra.Keys) { $arguments[$key] = $Extra[$key] }
    try { Invoke-Restoration @arguments 6>$null; return '' } catch { return "$_" }
}

function Invoke-Case($Case, [hashtable]$Extra = @{}) {
    $calls = $Case.Calls
    $arguments = @{
        InstallDir = $Case.Install; Stage = $Case.Stage; BackupDir = $Case.Backup; Build = {}; Validate = {}
        Close = { [void]$calls.Add('close') }.GetNewClosure()
        Start = { [void]$calls.Add('start'); 0 }.GetNewClosure()
        Verify = { [void]$calls.Add('verify') }.GetNewClosure()
    }
    foreach ($key in $Extra.Keys) { $arguments[$key] = $Extra[$key] }
    try { Invoke-Deployment @arguments 6>$null; return '' } catch { return "$_" }
}

$script:stubs = @()
try {
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    $work = (Get-Item -LiteralPath $work).FullName
    $case = New-Case 'compilation'
    $before = Get-Snapshot $case.Install
    $failing = Join-Path $work 'compilation\fail.cmd'
    Write-Files (Split-Path $failing) @{ 'fail.cmd' = '@exit /b 2'; 'x.cpp' = 'int x;'; 'x.dll' = 'old binary' }
    $message = Invoke-Case $case @{ Build = {
        Update-Native $failing (Join-Path $work 'compilation\x.cpp') (Join-Path $work 'compilation\x.dll') 6>$null }.GetNewClosure() }
    Assert ($message -match 'Compilation native') 'échec de compilation signalé'
    Assert ((Get-Snapshot $case.Install) -eq $before -and $case.Calls.Count -eq 0) 'installation identique, rien fermé'
    Assert (-not (Test-Path (Join-Path $work 'compilation\x.dll.srchash'))) "aucune empreinte pour l'ancien binaire"

    $source = Join-Path $work 'compilation\x.cpp'
    $binary = Join-Path $work 'compilation\y.dll'
    $counter = Join-Path $work 'compilation\count.txt'
    $build = Join-Path $work 'compilation\ok.cmd'
    Set-Content $build -Encoding ASCII -Value "@echo x>>`"$counter`"`r`n@echo bin>`"$binary`""
    foreach ($i in 1, 2) { Update-Native $build $source $binary 6>$null }
    Assert (@(Get-Content $counter).Count -eq 1) 'sources inchangées : pas de recompilation'
    Set-Content (Join-Path $work 'compilation\h.h') 'int h;'
    Set-Content $source '#include "h.h"'
    Update-Native $build $source $binary 6>$null
    Set-Content (Join-Path $work 'compilation\h.h') 'int h2;'
    Update-Native $build $source $binary 6>$null
    Assert (@(Get-Content $counter).Count -eq 3) 'source ou en-tête modifié : recompilation'

    $case = New-Case 'copie-interrompue'
    $before = Get-Snapshot $case.Install
    $count = [pscustomobject]@{ N = 0 }
    $message = Invoke-Case $case @{ CopyFile = {
        param($From, $To)
        $count.N++
        if ($count.N -ge 3 -and $count.N -le 5) { throw 'panne simulée' }
        Copy-Item -LiteralPath $From -Destination $To -Force
    }.GetNewClosure() }
    Assert ($message -match 'panne simulée' -and $message -match 'restaurée') 'échec signalé avec restauration'
    Assert ((Get-Snapshot $case.Install) -eq $before) "version précédente restaurée à l'octet près"
    Assert (($case.Calls -join ',') -eq 'close,close,start,verify') 'redémarrage de la version précédente'

    $case = New-Case 'verification'
    $before = Get-Snapshot $case.Install
    $calls = $case.Calls
    $message = Invoke-Case $case @{ Verify = {
        [void]$calls.Add('verify')
        if (@($calls -eq 'verify').Count -eq 1) { throw 'frontend absent' }
    }.GetNewClosure() }
    Assert ($message -match 'frontend absent') 'échec de vérification signalé'
    Assert ((Get-Snapshot $case.Install) -eq $before) 'version précédente restaurée'
    Assert (($calls -join ',') -eq 'close,start,verify,close,start,verify') 'fermeture, restauration, redémarrage, vérification'

    $case = New-Case 'obsoletes'
    $message = Invoke-Case $case @{ NoStart = $true }
    Assert (-not $message -and (Test-Path (Join-Path $case.Install 'Glass-v5\old.dll'))) 'sans manifeste : rien retiré'
    Assert (($case.Calls -join ',') -eq 'close') '-NoStart : ni démarrage ni vérification'
    Assert ((Get-Content (Join-Path $case.Install 'Glass-v5\app.dll')) -eq 'v2') 'fichier mis à jour'
    Assert ((Get-Content (Join-Path $case.Install 'Glass-v5\caelestia.enabled') -Raw).Trim() -eq '') 'marqueur existant conservé'
    Remove-Item (Join-Path $case.Stage 'Glass-v5\new\extra.dll')
    Add-Content (Join-Path $case.Install 'deploy-manifest.txt') 'Glass-v5\catalog.json', '..\outside.txt'
    Set-Content (Join-Path $work 'obsoletes\outside.txt') 'x'
    $message = Invoke-Case $case @{ NoStart = $true; BackupDir = "$($case.Backup)2" }
    Assert (-not $message -and -not (Test-Path (Join-Path $case.Install 'Glass-v5\new\extra.dll'))) 'obsolète du manifeste retiré'
    Assert (Test-Path "$($case.Backup)2\Glass-v5\new\extra.dll") 'et présent dans la sauvegarde'
    Assert ((Test-Path (Join-Path $case.Install 'Glass-v5\old.dll')) -and (Test-Path (Join-Path $case.Install 'Glass-v5\catalog.json')) -and
        (Test-Path (Join-Path $work 'obsoletes\outside.txt'))) 'hors manifeste, protégé ou hors installation : conservé'

    $case = New-Case 'simulation'
    $before = Get-Snapshot $case.Install
    $message = Invoke-Case $case @{ Simuler = $true }
    Assert (-not $message -and (Get-Snapshot $case.Install) -eq $before) 'installation inchangée'
    Assert ($case.Calls.Count -eq 0 -and -not (Test-Path $case.Backup)) 'ni fermeture ni sauvegarde'
    $message = Invoke-Case $case @{ Simuler = $true; Validate = { throw 'QML cassé' } }
    Assert ($message -match 'serait refusé' -and (Get-Snapshot $case.Install) -eq $before) 'validation en échec signalée'
    $message = Invoke-Case $case @{ Validate = { throw 'QML cassé' } }
    Assert ($message -match 'QML' -and $case.Calls.Count -eq 0 -and (Get-Snapshot $case.Install) -eq $before) 'déploiement refusé'

    $case = New-Case 'verrou'
    $before = Get-Snapshot $case.Install
    $handle = [IO.File]::Open((Join-Path $case.Install 'Glass-v5\app.dll'), 'Open', 'Read', 'Read')
    try { $message = Invoke-Case $case } finally { $handle.Dispose() }
    Assert ($message -match 'verrouillé') 'fichier verrouillé signalé'
    Assert ((Get-Snapshot $case.Install) -eq $before) 'installation identique'
    Assert (($case.Calls -join ',') -eq 'close,close,start,verify') 'application relancée'

    $case = New-Case 'sauvegarde'
    $before = Get-Snapshot $case.Install
    $handle = [IO.File]::Open((Join-Path $case.Install 'Glass-v5\app.dll'), 'Open', 'ReadWrite', 'None')
    try { $message = Invoke-Case $case } finally { $handle.Dispose() }
    Assert ($message -match 'Sauvegarde') 'échec de sauvegarde signalé'
    Assert ($case.Calls.Count -eq 0 -and (Get-Snapshot $case.Install) -eq $before) 'arrêt avant fermeture, installation identique'

    Write-Host 'journal-et-terminal' -ForegroundColor Cyan
    $log = Join-Path $work 'frontend.log'
    Set-Content $log 'x: module "Old.One" is not installed'
    $mark = (Get-Item $log).Length
    Assert (-not (Get-NewQmlErrors $log $mark)) 'ancienne erreur ignorée'
    Add-Content $log '1: QQmlApplicationEngine failed to load component'
    Assert ([bool](Get-NewQmlErrors $log $mark)) 'nouvelle erreur détectée'
    $staged = Join-Path $work 'terminal\stage'
    $installed = Join-Path $work "terminal\l'installation"
    Write-Files $staged @{ 'Profile.ps1' = ". '__WINLESTIA_TERMINAL__\Banner.ps1'"; 'a.lua' = '__WINLESTIA_TERMINAL_FWD__' }
    Write-Files $installed @{ 'install-result.json' = '{}' }
    Expand-TerminalPlaceholders $staged $installed
    Assert ((Get-Content (Join-Path $staged 'Profile.ps1')) -eq ". '$($installed.Replace("'", "''"))\Banner.ps1'") 'chemin PowerShell'
    Assert ((Get-Content (Join-Path $staged 'a.lua')) -eq $installed.Replace('\', '/')) 'chemin Lua'

    Set-Content (Join-Path $work 'compilation\env.cmd') -Encoding ASCII -Value '@exit /b 0'
    Set-Content $build -Encoding ASCII -Value "@call `"%~dp0env.cmd`"`r`n@echo x>>`"$counter`"`r`n@echo bin>`"$binary`""
    Update-Native $build $source $binary 6>$null
    Set-Content (Join-Path $work 'compilation\env.cmd') -Encoding ASCII -Value '@exit /b 0 & rem 2'
    Update-Native $build $source $binary 6>$null
    Assert (@(Get-Content $counter).Count -eq 5) "script d'environnement appelé modifié : recompilation"
    $real = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\backend'
    $hash = Get-NativeSourceHash (Join-Path $real 'build-rescue.cmd') (Join-Path $real 'Secours.cpp')
    Assert ($hash -match (Get-Sha (Join-Path $real 'build-env.cmd'))) 'build-env.cmd dans l''empreinte réelle'

    Write-Host 'natifs-ci' -ForegroundColor Cyan
    $repo = Join-Path $work 'ci'
    Write-Files $repo @{
        'src\backend\build-rescue.cmd' = '@exit /b 1'; 'src\backend\Secours.cpp' = 'x'
        'src\backend\native\SECOURS_BUREAU.exe' = 'old'; 'src\native\qtglass\QtGlassBackdrop.cpp' = 'x'
        'src\native\qtglass\build-qt-glass.cmd' = "@echo dll>`"%~dp0..\..\..\build\QtGlassBackdrop.dll`""
    }
    foreach ($name in 'build-backdrop', 'build-process-audio', 'build-taskbar-rescue') {
        Write-Files $repo @{ "src\backend\$name.cmd" = '@exit /b 1' }
    }
    foreach ($name in 'GlassBackdrop.cpp', 'ProcessAudio.cpp', 'TaskbarRescue.cpp') { Write-Files $repo @{ "src\backend\$name" = 'x' } }
    New-Item -ItemType Directory -Force -Path (Join-Path $repo 'build'), (Join-Path $repo 'tools'), (Join-Path $repo 'installer') | Out-Null
    Copy-Item (Join-Path $PSScriptRoot 'Stage.ps1') (Join-Path $repo 'installer')
    Copy-Item (Join-Path (Split-Path $PSScriptRoot -Parent) 'tools\build-native.ps1') (Join-Path $repo 'tools')
    $warnings = @(& (Join-Path $repo 'tools\build-native.ps1') -QtOnly 3>&1 6>$null | Where-Object { "$_" -match 'ne correspond pas' })
    Assert ($warnings.Count -eq 1 -and "$warnings" -match 'SECOURS_BUREAU') '-CI : natif présent mais périmé signalé'

    $case = New-Case 'processus-tue'
    $before = Get-Snapshot $case.Install
    $child = Join-Path $work 'processus-tue\child.ps1'
    Set-Content $child -Encoding UTF8 -Value @'
param($Scripts, $Install, $Stage, $Backup)
. (Join-Path $Scripts 'Deploy-Core.ps1')
$script:n = 0
Invoke-Deployment -InstallDir $Install -Stage $Stage -BackupDir $Backup -Build {} -Validate {} -Close {} -Start {} -Verify {} `
    -CopyFile { param($From, $To) Copy-Item -LiteralPath $From -Destination $To -Force
        $script:n++; if ($script:n -eq 3) { [Environment]::Exit(9) } }
'@
    $output = & powershell -NoProfile -ExecutionPolicy Bypass -File $child $PSScriptRoot $case.Install $case.Stage $case.Backup
    Assert ($LASTEXITCODE -eq 9 -and (Get-Snapshot $case.Install) -ne $before) 'processus tué : installation mélangée'
    Assert ("$output" -match '-Restaurer') 'commande de reprise affichée avant la fermeture'
    Assert (Test-Path (Join-Path $case.Backup 'pending.json')) 'marqueur en attente présent'
    $mixed = Get-Snapshot $case.Install
    $message = Invoke-Case $case @{ BackupDir = "$($case.Backup)2" }
    Assert ($message -match '-Restaurer' -and $case.Calls.Count -eq 0) 'nouveau déploiement refusé avant fermeture'
    Assert ((Get-Snapshot $case.Install) -eq $mixed -and -not (Test-Path "$($case.Backup)2")) 'aucune sauvegarde de l''état mélangé'
    $saved = Join-Path $case.Backup (Get-ChildItem $case.Backup -Recurse -File -Filter app.dll |
        Select-Object -First 1).FullName.Substring($case.Backup.Length + 1)
    $original = [IO.File]::ReadAllBytes($saved)
    $marker = Join-Path $case.Backup 'pending.json'
    Add-Content $saved 'x'
    Assert ((Invoke-Restore $case) -match 'Sauvegarde abîmée') 'sauvegarde modifiée : refus'
    Remove-Item $saved
    Assert ((Invoke-Restore $case) -match 'Sauvegarde abîmée') 'sauvegarde manquante : refus'
    [IO.File]::WriteAllBytes($saved, $original)
    $text = [IO.File]::ReadAllText($marker)
    [IO.File]::WriteAllText($marker, ($text -replace '"Sha":', '"Ancien":'))
    Assert ((Invoke-Restore $case) -match 'sans empreintes') 'marqueur sans empreintes : refus'
    [IO.File]::WriteAllText($marker, $text)
    Assert ($case.Calls.Count -eq 0 -and (Get-Snapshot $case.Install) -eq $mixed) 'aucun refus ne ferme ni ne modifie'
    $message = Invoke-Restore $case @{ Close = { Add-Content $saved 'x' }.GetNewClosure() }
    Assert ($message -match 'incomplète' -and (Test-Path $marker)) 'contrôle final par empreinte et non par la sauvegarde'
    [IO.File]::WriteAllBytes($saved, $original)
    $message = Invoke-Restore $case @{ Start = { throw 'tâche désactivée' } }
    Assert ($message -match '-Restaurer .*-Sauvegarde .*-NoStart' -and (Test-Path $marker)) 'redémarrage en échec : issue indiquée'
    $case.Calls.Clear()
    $message = Invoke-Restore $case
    Assert (-not $message -and (Get-Snapshot $case.Install) -eq $before) "-Restaurer : installation identique à l'octet près"
    Assert (($case.Calls -join ',') -eq 'close,start,verify') 'fermeture, redémarrage, vérification'
    Assert ((Test-Path "$($case.Backup)\finished.json") -and -not (Test-Path "$($case.Backup)\pending.json")) 'marqueur clos'
    Assert ((Invoke-Restore $case) -match 'Aucune sauvegarde') 'rien à restaurer ensuite'

    $case = New-Case 'tache-en-echec'
    $before = Get-Snapshot $case.Install
    $calls = $case.Calls
    $message = Invoke-Case $case @{
        Start = { [void]$calls.Add('start'); throw 'tâche désactivée' }.GetNewClosure()
        Fallback = { [void]$calls.Add('direct'); 0 }.GetNewClosure()
    }
    Assert (($calls -join ',') -eq 'close,start,close,start,direct,verify') 'lancement direct après échec de la tâche'
    Assert ($message -match 'restaurée et redémarrée' -and (Get-Snapshot $case.Install) -eq $before) 'restauré et redémarré'
    Assert (Test-Path (Join-Path $case.Backup 'finished.json')) 'marqueur clos'

    $case = New-Case 'redemarrage-impossible'
    $before = Get-Snapshot $case.Install
    $message = Invoke-Case $case @{ Start = { throw 'tâche' }; Fallback = { throw 'direct' } }
    Assert ($message -match '-Restaurer .*-NoStart' -and (Get-Snapshot $case.Install) -eq $before) 'retour arrière : issue indiquée'
    Assert (-not (Invoke-Restore $case @{ NoStart = $true }) -and (Test-Path "$($case.Backup)\finished.json")) 'issue : marqueur clos'

    $case = New-Case 'nettoyage-en-echec'
    $cwd = [Environment]::CurrentDirectory
    try {
        $message = Invoke-Case $case @{ CopyFile = {
            param($From, $To)
            Copy-Item -LiteralPath $From -Destination $To -Force
            if ($To -like '*new\extra.dll') { [Environment]::CurrentDirectory = Split-Path $To -Parent; throw 'panne' }
        } }
    } finally { [Environment]::CurrentDirectory = $cwd }
    Assert ($message -match 'échoué' -and $message -match 'dossier ') 'erreur de nettoyage signalée, échec remonté'
    Assert (($case.Calls -join ',') -eq 'close,close,start,verify') 'redémarrage tenté'

    $case = New-Case 'restauration-d-un-fichier-en-echec'
    $before = Get-Snapshot $case.Install
    $held = @{}
    try {
        $message = Invoke-Case $case @{ CopyFile = {
            param($From, $To)
            Copy-Item -LiteralPath $From -Destination $To -Force
            if ($To -like '*app.dll') { $held.Handle = [IO.File]::Open($To, 'Open', 'Read', 'Read'); throw 'panne' }
        }.GetNewClosure() }
    } finally { if ($held.Handle) { $held.Handle.Dispose() } }
    Assert ($message -match 'INCOMPLÈTE' -and $message -match '-Restaurer') 'restauration incomplète signalée avec la commande'
    Assert (($case.Calls -join ',') -eq 'close,close,start,verify') 'redémarrage tenté'
    Assert (Test-Path (Join-Path $case.Backup 'pending.json')) 'marqueur conservé'
    Assert (-not (Invoke-Restore $case) -and (Get-Snapshot $case.Install) -eq $before) 'reprise : installation identique'

    Write-Host 'fermeture-et-processus' -ForegroundColor Cyan
    $fake = Join-Path $work 'processus\install'
    $backend = Join-Path $fake 'Glass-v5\Winlestia.exe'
    $frontend = Join-Path $fake 'Caelestia-Windows\.venv\Scripts\pythonw.exe'
    New-Item -ItemType Directory -Force -Path (Split-Path $backend), (Split-Path $frontend) | Out-Null
    New-Stub $backend
    Copy-Item $backend $frontend
    $closer = Join-Path $PSScriptRoot 'Close-Winlestia.ps1'
    & $closer -AppRoot $fake
    Start-Sleep -Milliseconds 500
    Assert (-not (Test-Path "$backend.calls")) 'Close sans backend en cours : exécutable non lancé'
    $data = $env:WINLESTIA_DATA_DIR
    New-Item -ItemType Directory -Force -Path $data | Out-Null
    $rescue = Join-Path $fake 'Glass-v5\RETABLIR_BARRE_WINDOWS.exe'
    Copy-Item $backend $rescue
    & $closer -AppRoot $fake
    Assert (Test-Path (Join-Path $data 'arret-voulu')) 'Close sans backend : arret voulu pose'
    Assert (-not (Test-Path "$rescue.calls")) 'rien a retablir : secours non lance'
    Set-Content (Join-Path $data 'icones-masquees') ''
    & $closer -AppRoot $fake 3>$null
    Assert (Test-Path "$rescue.calls") 'icones non retablies : secours lance avant la fin'
    Remove-Item (Join-Path $data 'icones-masquees'), "$rescue.calls"
    $orphan = Start-Stub $frontend 'frontend.py'
    & $closer -AppRoot $fake
    Assert (-not (Test-Path "$backend.calls") -and $orphan.HasExited) 'frontend orphelin fermé sans --quit'
    $cli = Join-Path $fake 'cli\winlestia.exe'
    New-Item -ItemType Directory -Force -Path (Split-Path $cli) | Out-Null
    Copy-Item $backend $cli
    $tool = Start-Stub $cli 'status'
    Assert (-not (Get-InstallProcesses $fake).Backend) 'cli seul : pas compté comme backend'
    & $closer -AppRoot $fake
    Assert (-not (Test-Path "$backend.calls") -and $tool.HasExited) 'cli seul : fermé sans --quit'
    $gated = -not (Test-Path "$backend.calls")

    Remove-Item "$frontend.calls"
    $log = Join-Path $work 'processus\frontend.log'
    Set-Content $log ('ancien ' * 50)
    $running = Start-Stub $backend '--qt-shell'
    $front = Start-Stub $frontend 'frontend.py'
    $found = Get-InstallProcesses $fake
    Assert ($found.Backend -contains $running.Id -and $found.Frontend -contains $front.Id) 'backend et frontend repérés'
    $mark = (Get-Item $log).Length
    $line = "00:00:00 demarrage frontend pid=$($front.Id) python=3.12.10"
    Add-Content $log $line
    function Invoke-Verify { try { Test-Winlestia $fake $log $mark -Timeout 3 -Stable 1; '' } catch { "$_" } }
    Assert (-not (Invoke-Verify)) 'vérification réussie'
    Add-Content $log '1: QQmlApplicationEngine failed to load component'
    Assert ((Invoke-Verify) -match 'Erreur QML') 'erreur QML détectée'
    Copy-Item $log "$log.1" -Force
    Set-Content $log 'neuf'
    Assert ((Get-Item $log).Length -lt $mark -and -not (Get-Content $log | Select-String 'pid=')) 'ligne de démarrage seulement dans .1'
    Assert ((Get-Item $log).Length -lt $mark -and (Invoke-Verify) -match 'Erreur QML') 'journal renouvelé : erreur lue dans .1'
    Set-Content "$log.1" ('ancien ' * 50)
    Set-Content $log 'module "A.B" is not installed', $line
    Assert ((Invoke-Verify) -match 'Erreur QML') 'journal renouvelé : erreur lue dans le nouveau'
    Set-Content $log 'neuf', $line
    Assert (-not (Invoke-Verify)) 'journal renouvelé sans erreur'

    Write-Host 'journal-du-shell' -ForegroundColor Cyan
    function Invoke-LogCheck { try { Assert-ShellLog $fake $log; '' } catch { "$_" } }
    Remove-Item "$log.1"
    Set-Content $log $line
    Assert (-not (Invoke-LogCheck)) 'ligne présente dans .log'
    Move-Item $log "$log.1" -Force
    Set-Content $log 'suite'
    Assert (-not (Invoke-LogCheck)) 'ligne présente seulement dans .log.1'
    Assert (-not (Test-StartLine 'frontend pid=29176 python' 291) -and (Test-StartLine 'frontend pid=29176 python' 29176)) `
        'un pid préfixe d''un autre n''est pas confondu'
    Remove-Item "$log.1"
    Set-Content $log "00:00:00 demarrage frontend pid=$($front.Id)9 python=3.12.10"
    $case = New-Case 'journal-perime'
    $before = Get-Snapshot $case.Install
    $check = { Assert-ShellLog $fake $log }.GetNewClosure()
    $built = New-Object Collections.ArrayList
    $message = Invoke-Case $case @{ CheckLog = $check; Build = { [void]$built.Add(1) }.GetNewClosure() }
    Assert ($message -match 'PowerShell normale' -and -not $built.Count -and -not $case.Calls.Count) 'journal périmé : arrêt avant tout'
    Assert ((Get-Snapshot $case.Install) -eq $before -and -not (Test-Path $case.Backup)) 'journal périmé : rien copié ni sauvegardé'
    $warnings = @(Invoke-Case $case @{ CheckLog = $check; Simuler = $true } 3>&1)
    Assert ("$warnings" -match 'PowerShell normale' -and $warnings[-1] -eq '') '-Simuler : simple avertissement'
    Assert (-not (Invoke-Case $case @{ CheckLog = $check; NoStart = $true })) '-NoStart : pas de contrôle du journal'

    # Vraie vérification sur des processus factices ; le journal ne reçoit jamais la ligne de démarrage.
    $verify = { param($Mark, $Restoring)
        Test-Winlestia $fake $log $Mark -Timeout 3 -Stable 1 -Restoring:([bool]$Restoring) }.GetNewClosure()
    $case = New-Case 'ligne-absente-apres-demarrage'
    $before = Get-Snapshot $case.Install
    $calls = $case.Calls
    $warnings = @(Invoke-Case $case @{ Verify = $verify; Fallback = { [void]$calls.Add('direct'); 0 }.GetNewClosure() } 3>&1)
    Assert ($warnings[-1] -match 'absent de .*restaurée et redémarrée' -and (Get-Snapshot $case.Install) -eq $before) `
        'ligne absente : restauration'
    Assert (($calls -join ',') -eq 'close,start,close,start' -and "$warnings" -match 'non vérifiables') `
        'retour arrière : simple avertissement'
    Assert (Test-Path "$($case.Backup)\finished.json") 'retour arrière réussi : marqueur clos'

    $case = New-Case 'restaurer-journal-perime'
    $before = Get-Snapshot $case.Install
    Invoke-Case $case @{ Start = { throw 'tâche' } } | Out-Null
    $result = @(Invoke-Restore $case @{ Verify = $verify } 3>&1)
    Assert ($result[-1] -eq '' -and "$result" -match 'non vérifiables' -and
        (Get-Snapshot $case.Install) -eq $before) '-Restaurer non bloqué'

    Write-Host 'renouvellement-pendant-le-demarrage' -ForegroundColor Cyan
    Set-Content $log ('ancien ' * 50)
    $mark = (Get-Item $log).Length
    Copy-Item $log "$log.1" -Force
    Set-Content $log $line
    Assert ((Get-Item $log).Length -lt $mark -and -not (Invoke-Verify)) 'journal renouvelé au démarrage : ligne trouvée'
    Set-Content $log ('ancien ' * 50)
    $late = "Start-Sleep 2; Add-Content -LiteralPath '$log' -Value '$line'"
    $writer = Start-Process powershell -ArgumentList '-NoProfile', '-Command', "`"$late`"" -WindowStyle Hidden -PassThru
    $script:stubs += $writer
    try { Test-Winlestia $fake $log $mark -Timeout 15 -Stable 1; $message = '' } catch { $message = "$_" }
    Assert (-not $message) 'ligne écrite en retard : attendue'
    $writer.WaitForExit()
    Set-Content $log $line
    Stop-Process -Id $front.Id -Force; $front.WaitForExit()
    Set-Content $log 'neuf'
    Assert (-not (Invoke-LogCheck)) 'aucun frontend : pas de contrôle'
    Assert ((Invoke-Verify) -match 'absent') 'frontend absent détecté'
    & $closer -AppRoot $fake
    Assert ((Get-Content "$backend.calls") -contains '--quit' -and $running.HasExited) 'backend en cours : --quit envoyé puis arrêt'
    Remove-Item "$backend.calls"
    Start-WinlestiaDirect $fake $log | Out-Null
    $until = (Get-Date).AddSeconds(10)
    while (-not (Test-Path "$backend.calls") -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 100 }
    Assert ((Get-Content "$backend.calls") -eq '--qt-shell') 'lancement direct avec --qt-shell'
    & $closer -AppRoot $fake

    # Câblage de Deploy-Local.ps1 dans un faux dépôt (faux dotnet, faux Python), installation vide, -NoStart.
    if ($gated) {
        Write-Host 'cablage-Deploy-Local' -ForegroundColor Cyan
        $repo = Join-Path $work 'repo'
        $files = @{ 'tools\build-native.ps1' = ''; 'build\QtGlassBackdrop.dll' = 'q'; 'src\backend\Inventory.ps1' = 'i'
            'src\frontend\frontend.py' = 'f'; 'src\frontend\app_main.py' = 'a'; 'src\frontend\qml\Main.qml' = 'm'
            'src\winjets\builtin\w\widget.json' = '{}'; 'src\terminal\clink\a' = 'c'; 'src\terminal\clink-profile\b' = 'c'
            'python.cmd' = '@exit /b 0' }
        foreach ($n in 'GlassBackdrop.dll', 'ProcessAudio.dll', 'SECOURS_BUREAU.exe', 'RETABLIR_BARRE_WINDOWS.exe') {
            $files["src\backend\native\$n"] = 'n'
        }
        foreach ($n in 'Profile.ps1', 'Banner.ps1', 'Colors.ps1', 'ConfigurePackagedCmd.ps1', 'Configure-Policy.ps1', 'sync_theme.py',
            'install.py', 'theme-template.json', 'winlestia.ico') { $files["src\terminal\$n"] = 't' }
        Write-Files $repo $files
        New-Item -ItemType Directory -Force -Path (Join-Path $repo 'installer') | Out-Null
        foreach ($n in 'Deploy-Local.ps1', 'Deploy-Core.ps1', 'Stage.ps1', 'Close-Winlestia.ps1') {
            Copy-Item (Join-Path $PSScriptRoot $n) (Join-Path $repo 'installer')
        }
        $wrapper = Join-Path $repo 'run.ps1'
        Set-Content $wrapper -Encoding UTF8 -Value @'
param($Repo, $Install, [switch]$Restore, [switch]$WithStart)
function global:schtasks { '<Command>C:\ailleurs\Glass-v5\Winlestia.exe</Command>'; $global:LASTEXITCODE = 0 }
$env:LOCALAPPDATA = Join-Path $Repo 'appdata'
$env:WINLESTIA_DATA_DIR = Join-Path $Repo 'data'
function global:dotnet {
    $line = "$args"
    $out = $args[[array]::IndexOf($args, '-o') + 1]
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $name = if ($line -match 'Sensors') { 'Winlestia.Sensors.exe' } elseif ($line -match 'Files') { 'Winlestia.Files.exe' }
            elseif ($line -match 'cli') { 'winlestia.exe' } else { 'Winlestia.exe' }
    Set-Content (Join-Path $out $name) 'faux'
    $global:LASTEXITCODE = 0
}
$options = @{ InstallDir = $Install; Python = Join-Path $Repo 'python.cmd'; NoStart = -not $WithStart; Restaurer = $Restore }
& (Join-Path $Repo 'installer\Deploy-Local.ps1') @options
exit $LASTEXITCODE
'@
        $empty = Join-Path $work 'vide'
        New-Item -ItemType Directory -Force -Path $empty | Out-Null
        $run = { param([switch]$Restore)
            $extra = @(if ($Restore) { '-Restore' })
            $ErrorActionPreference = 'Continue'
            $output = & powershell -NoProfile -ExecutionPolicy Bypass -File $wrapper $repo $empty @extra 2>&1
            [pscustomobject]@{ Code = $LASTEXITCODE; Text = "$output" }
        }
        $result = & $run
        Assert ($result.Code -eq 0 -and (Test-Path (Join-Path $empty 'Glass-v5\Winlestia.exe'))) 'déploiement sur installation vide'
        Assert ([bool](Get-ChildItem (Join-Path $repo 'build\backups\*\finished.json'))) 'marqueur clos'
        $marker = Get-ChildItem (Join-Path $repo 'build\backups\*\finished.json') | Select-Object -First 1
        Rename-Item $marker.FullName 'pending.json'
        Start-Sleep -Seconds 1
        $result = & $run
        Assert ($result.Code -eq 1 -and $result.Text -match '-Restaurer') 'marqueur en attente : refus, code 1'
        $output = & { $ErrorActionPreference = 'Continue'
            & powershell -NoProfile -ExecutionPolicy Bypass -File $wrapper $repo $empty -Restore -WithStart 2>&1 }
        Assert ($LASTEXITCODE -ne 0 -and "$output" -match 'WinlestiaShell' -and
            [bool](Get-ChildItem (Join-Path $repo 'build\backups\*\pending.json'))) '-Restaurer : autre installation dans la tâche, refus'
        $result = & $run -Restore
        Assert ($result.Code -eq 0 -and -not (Get-ChildItem $empty -Recurse -File)) '-Restaurer : installation de nouveau vide'
    }
} finally {
    foreach ($p in $script:stubs) { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }
    Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith("$work\") } |
        ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Milliseconds 500
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:failures) { Write-Host "$($script:failures) échec(s)." -ForegroundColor Red; exit 1 }
Write-Host 'Tous les tests passent.' -ForegroundColor Green
exit 0
