# PowerShell 5.1 / Close-Winlestia.ps1 / Nettoyage ciblé de l'installeur, jamais d'autres applications Python.
param([Parameter(Mandatory=$true)][string]$AppRoot,[switch]$ListOnly)
$ErrorActionPreference='Stop'
$installRoot=[IO.Path]::GetFullPath($AppRoot).TrimEnd('\')+'\'
if($installRoot.Length -lt 12 -or $installRoot -eq [IO.Path]::GetPathRoot($installRoot)){throw 'Unexpected installation root'}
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
if($running -and (Test-Path -LiteralPath $backend)){
$quit=Start-Process -FilePath $backend -ArgumentList '--quit' -WindowStyle Hidden -PassThru
$quit.WaitForExit(1000) | Out-Null}
$until=[DateTime]::UtcNow.AddSeconds(4)
do{ $remaining=@($targets | Where-Object {Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue});if(!$remaining){break};
Start-Sleep -Milliseconds 100 }while([DateTime]::UtcNow -lt $until)
foreach($target in $remaining){$live=Get-CimInstance Win32_Process -Filter "ProcessId=$($target.ProcessId)";
if($live -and $live.ExecutablePath -eq $target.ExecutablePath){Stop-Process -Id $target.ProcessId -Force -ErrorAction SilentlyContinue}}
# Balayage final : tout processus restant dont l'exécutable est sous la racine d'installation (hors désinstalleur) garde des fichiers
# verrouillés.
Start-Sleep -Milliseconds 300
foreach($left in @(Get-CimInstance Win32_Process | Where-Object {$_.ExecutablePath -and $_.ExecutablePath.StartsWith($installRoot,
    [StringComparison]::OrdinalIgnoreCase) -and $_.Name -notlike 'unins*.exe' -and $_.ProcessId -ne $PID})){
        Stop-Process -Id $left.ProcessId -Force -ErrorAction SilentlyContinue}
