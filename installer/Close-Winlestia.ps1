# PowerShell 5.1 / Close-Winlestia.ps1 / Nettoyage ciblé de l'installeur, jamais d'autres applications Python.
param([Parameter(Mandatory=$true)][string]$AppRoot,[switch]$ListOnly,[int]$ExcludePid=0,[int]$ExcludeParent=0)
$ErrorActionPreference='Stop'
$installRoot=[IO.Path]::GetFullPath($AppRoot).TrimEnd('\')+'\'
if($installRoot.Length -lt 6 -or $installRoot -eq [IO.Path]::GetPathRoot($installRoot)){throw 'Unexpected installation root'}
$targets=@(Get-CimInstance Win32_Process | Where-Object {
 $_.ExecutablePath -and $_.ExecutablePath.StartsWith($installRoot,[StringComparison]::OrdinalIgnoreCase) -and
 (($_.Name -in @('Winlestia.exe','Panneaux.Glass.exe')) -or ($_.Name -in @('python.exe','pythonw.exe') -and
     $_.CommandLine -match '(frontend\.py|sync_theme\.py)'))
})
if($ListOnly){$targets | Select-Object ProcessId,Name;return}
# --quit signale un évènement commun à toute la session : sans backend de CETTE installation en cours, il fermerait
# le shell d'une autre (essai sur un dossier factice contenant un exécutable compilé).
# Par chemin : cli\winlestia.exe porte le même nom que le backend.
$exes=@('Glass-v5\Winlestia.exe','Glass-v5\Panneaux.Glass.exe') | ForEach-Object {$installRoot+$_}
$running=@($targets | Where-Object {$_.ExecutablePath -in $exes})
$backend=Join-Path $installRoot 'Glass-v5\Winlestia.exe'
if(-not (Test-Path -LiteralPath $backend)){$backend=Join-Path $installRoot 'Glass-v5\Panneaux.Glass.exe'}
# Arrêt voulu : posé avant tout, pour que le gardien ne relance pas Winlestia (retiré au démarrage suivant).
# Posé même sans moteur en cours : aucune relance ne doit tomber pendant le remplacement des fichiers.
$data=if($env:WINLESTIA_DATA_DIR){$env:WINLESTIA_DATA_DIR}else{Join-Path $env:LOCALAPPDATA 'Panneaux'}
if(Test-Path -LiteralPath $data){Set-Content -LiteralPath (Join-Path $data 'arret-voulu') -Value '' -ErrorAction SilentlyContinue}
if($running -and (Test-Path -LiteralPath $backend)){
$quit=Start-Process -FilePath $backend -ArgumentList '--quit' -WindowStyle Hidden -PassThru
$quit.WaitForExit(1000) | Out-Null}
$until=[DateTime]::UtcNow.AddSeconds(4)
do{ $remaining=@($targets | Where-Object {Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue});if(!$remaining){break};
Start-Sleep -Milliseconds 100 }while([DateTime]::UtcNow -lt $until)
foreach($target in $remaining){$live=Get-CimInstance Win32_Process -Filter "ProcessId=$($target.ProcessId)";
if($live -and $live.ExecutablePath -eq $target.ExecutablePath){Stop-Process -Id $target.ProcessId -Force -ErrorAction SilentlyContinue}}
# Le gardien et le secours rétablissent la barre et les icônes après la mort du moteur : on les laisse finir (délai borné).
function Wait-Rescue {
    $until=[DateTime]::UtcNow.AddSeconds(15)
    do{ Start-Sleep -Milliseconds 300
        $busy=@(Get-CimInstance Win32_Process | Where-Object {$_.ExecutablePath -and
            $_.ExecutablePath.StartsWith($installRoot,[StringComparison]::OrdinalIgnoreCase) -and
            $_.Name -in @('RETABLIR_BARRE_WINDOWS.exe','SECOURS_BUREAU.exe')})
    }while($busy -and [DateTime]::UtcNow -lt $until)
}
# Témoins effacés par le gardien une fois la barre et les icônes réellement rendues.
function Test-Unrestored {
    (Test-Path -LiteralPath (Join-Path $installRoot 'Glass-v5\taskbar-session.json.pending')) -or
    (Test-Path -LiteralPath (Join-Path $data 'icones-masquees'))
}
Wait-Rescue
$rescue=Join-Path $installRoot 'Glass-v5\RETABLIR_BARRE_WINDOWS.exe'
if((Test-Unrestored) -and (Test-Path -LiteralPath $rescue)){
    try{ $run=Start-Process -FilePath $rescue -WindowStyle Hidden -PassThru; $run.WaitForExit(12000) | Out-Null }
    catch{ Write-Warning "Secours impossible : $($_.Exception.Message)" }
    if(Test-Unrestored){Write-Warning 'Barre ou icones Windows non retablies : lancez RETABLIR_BARRE_WINDOWS.exe.'}
}
# Balayage final : tout processus restant dont l'exécutable est sous la racine d'installation (hors désinstalleur) garde des fichiers
# verrouillés.
Start-Sleep -Milliseconds 300
foreach($left in @(Get-CimInstance Win32_Process | Where-Object {$_.ExecutablePath -and $_.ExecutablePath.StartsWith($installRoot,
    [StringComparison]::OrdinalIgnoreCase) -and $_.Name -notlike 'unins*.exe' -and $_.ProcessId -ne $PID -and
     $_.ProcessId -ne $ExcludePid -and
     $_.ProcessId -ne $ExcludeParent})){
        Stop-Process -Id $left.ProcessId -Force -ErrorAction SilentlyContinue}
