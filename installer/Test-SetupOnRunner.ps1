# Essai reel de l'installateur sur un runner GitHub jetable : installation, reparation, mise a jour depuis une disposition
# 1.0.4 et desinstallation. Modifie le profil courant : refuse de tourner ailleurs.
param([Parameter(Mandatory = $true)][string]$Setup)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Test-SetupOnRunner.ps1 ne tourne que sur un runner GitHub Actions.' }
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3

$Setup = (Get-Item -LiteralPath $Setup).FullName
$root = Split-Path $PSScriptRoot -Parent
$version = [string](([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version |
    Select-Object -First 1)
$log = Join-Path $env:TEMP 'WinlestiaSetup-silent.log'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Winlestia'
$verbKey = 'HKCU:\Software\Classes\Directory\shell\winlestia'
$data = Join-Path $env:LOCALAPPDATA 'Panneaux'
$desktopLink = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Winlestia.lnk'
$menu = [Environment]::GetFolderPath('Programs')

function Assert($Condition, [string]$Message) { if (-not $Condition) { throw "ECHEC : $Message" } }

# Code 0, ou 9 si le seul avertissement est la barre absente (session de runner sans bureau).
function Invoke-Setup([string]$Exe, [string]$Line) {
    if (Test-Path -LiteralPath $log) { Remove-Item -LiteralPath $log -Force }
    # Pas de -Wait : il attendrait aussi les processus laisses ouverts (explorer, Winlestia).
    $p = Start-Process -FilePath $Exe -ArgumentList $Line -PassThru
    $null = $p.Handle
    Assert ($p.WaitForExit(900000)) "$Line : toujours en cours apres 15 min"
    $journal = @(Get-Content -LiteralPath $log -ErrorAction SilentlyContinue)
    $warnings = @($journal | Where-Object { $_ -match ' warning: ' })
    $other = @($warnings | Where-Object { $_ -notmatch 'taskbar did not come back' })
    if ($p.ExitCode -eq 0 -or ($p.ExitCode -eq 9 -and $warnings -and -not $other)) { return }
    $journal | Write-Host
    throw "ECHEC : $Line : code $($p.ExitCode)"
}

# Lecture par Shell.Application : WScript.Shell perd les caracteres hors de la page de codes.
function Get-LinkTargets {
    $shell = New-Object -ComObject Shell.Application
    $links = @(Get-ChildItem -LiteralPath $menu -Filter *.lnk) + @(Get-Item -LiteralPath $desktopLink -ErrorAction SilentlyContinue)
    foreach ($l in $links) {
        $item = $shell.Namespace($l.DirectoryName).ParseName($l.Name)
        $target = if ($item -and $item.IsLink) { [string]$item.GetLink.Path } else { '' }
        [pscustomobject]@{ Name = $l.Name; Target = $target }
    }
}

function Test-Under([string]$Path, [string]$Dir) { $Path.StartsWith("$Dir\", [StringComparison]::OrdinalIgnoreCase) }

# Etat de la machine, pour comprendre un echec sans relancer trente minutes de fabrication.
function Show-State {
    Write-Host "--- code page $([Text.Encoding]::Default.CodePage), langue $((Get-UICulture).Name), menu $menu"
    Write-Host '--- raccourcis'
    $ansi = New-Object -ComObject WScript.Shell
    foreach ($l in @(Get-LinkTargets)) { Write-Host "$($l.Name) -> $($l.Target)" }
    foreach ($f in @(Get-ChildItem -LiteralPath $menu -Recurse -Filter *.lnk)) {
        Write-Host "$($f.FullName) (ANSI) -> $($ansi.CreateShortcut($f.FullName).TargetPath)"
    }
    Write-Host '--- inscription'
    Get-ItemProperty -LiteralPath $uninstallKey -ErrorAction SilentlyContinue | Out-String | Write-Host
    Write-Host '--- journal'
    Get-Content -LiteralPath $log -Tail 80 -ErrorAction SilentlyContinue | Write-Host
}

function Assert-Installed([string]$Dir) {
    foreach ($f in 'Glass-v5\Winlestia.exe', 'Glass-v5\Winlestia.Files.exe', 'Glass-v5\cli\winlestia.exe',
        'Glass-v5\RETABLIR_BARRE_WINDOWS.exe', 'Caelestia-Windows\.venv\Scripts\python.exe', 'Setup\WinlestiaSetup.exe',
        'install-manifest.txt') { Assert (Test-Path -LiteralPath (Join-Path $Dir $f)) "absent : $f" }
    foreach ($line in Get-Content -LiteralPath (Join-Path $Dir 'install-manifest.txt')) {
        $rel = $line.Split("`t")[0]
        Assert (Test-Path -LiteralPath (Join-Path $Dir $rel)) "livre mais absent : $rel"
    }
    $product = (Get-Item -LiteralPath (Join-Path $Dir 'Glass-v5\Winlestia.exe')).VersionInfo.ProductVersion
    Assert ($product.Split('+')[0] -eq $version) "version du moteur : $product"
    $entry = Get-ItemProperty -LiteralPath $uninstallKey
    Assert ($entry.DisplayVersion -eq $version) "version inscrite : $($entry.DisplayVersion)"
    Assert ($entry.InstallLocation -eq $Dir) "dossier inscrit : $($entry.InstallLocation)"
    Assert ($entry.QuietUninstallString -like '*--uninstall*--silent*') 'QuietUninstallString'
    $task = Get-ScheduledTask -TaskName WinlestiaShell
    Assert ($task.Actions[0].Execute.Trim('"') -eq (Join-Path $Dir 'Glass-v5\Winlestia.exe')) "tache : $($task.Actions[0].Execute)"
    Assert (Test-Path -LiteralPath $desktopLink) 'raccourci du Bureau'
    $links = @(Get-LinkTargets)
    Assert (@($links | Where-Object { Test-Under $_.Target $Dir }).Count -ge 4) 'raccourcis manquants'
    Assert (-not ($links | Where-Object { $_.Name -like 'sc.*' })) 'raccourci sans texte traduit'
}

function Uninstall-AndCheck([string]$Dir) {
    $files = Start-Process -FilePath (Join-Path $Dir 'Glass-v5\Winlestia.Files.exe') -ArgumentList '--register' -Wait -PassThru
    Assert ($files.ExitCode -eq 0 -and (Test-Path -LiteralPath "$verbKey\command")) 'verbe de dossier non pose avant le retrait'
    Set-Content -LiteralPath (Join-Path $Dir 'perso.txt') -Value 'a moi'
    New-Item -ItemType Directory -Force -Path $data | Out-Null
    Set-Content -LiteralPath (Join-Path $data 'ci-temoin.txt') -Value 'donnees'
    $quiet = (Get-ItemProperty -LiteralPath $uninstallKey).QuietUninstallString
    Assert ($quiet -match '^"([^"]+)"\s+(.+)$') "QuietUninstallString illisible : $quiet"
    Invoke-Setup $Matches[1] $Matches[2]
    # L'exe du desinstalleur part quelques secondes apres sa sortie.
    $until = (Get-Date).AddSeconds(30)
    while ((Test-Path -LiteralPath (Join-Path $Dir 'Setup')) -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 500 }
    foreach ($f in 'Glass-v5\Winlestia.exe', 'Glass-v5\Winlestia.Files.exe', 'Caelestia-Windows\.venv', 'Setup',
        'install-manifest.txt') { Assert (-not (Test-Path -LiteralPath (Join-Path $Dir $f))) "reste : $f" }
    Assert (-not (Get-ScheduledTask -TaskName WinlestiaShell -ErrorAction SilentlyContinue)) 'tache restante'
    Assert (-not (Test-Path -LiteralPath $uninstallKey)) 'entree de desinstallation restante'
    Assert (-not (Test-Path -LiteralPath $verbKey)) 'verbe de dossier restant'
    $environment = Get-Item -LiteralPath 'HKCU:\Environment'
    Assert (([string]$environment.GetValue('Path', '', 'DoNotExpandEnvironmentNames')) -notlike "*$Dir*") 'PATH non nettoye'
    foreach ($key in 'Run', 'RunOnce') {
        $path = "HKCU:\Software\Microsoft\Windows\CurrentVersion\$key"
        if (Test-Path -LiteralPath $path) {
            $item = Get-Item -LiteralPath $path
            $left = @($item.GetValueNames() | Where-Object { [string]$item.GetValue($_) -like "*$Dir*" })
            Assert (-not $left) "valeur $key restante"
        }
    }
    Assert (-not (@(Get-LinkTargets) | Where-Object { Test-Under $_.Target $Dir })) 'raccourci restant'
    Assert (Test-Path -LiteralPath (Join-Path $Dir 'perso.txt')) "fichier de l'utilisateur efface"
    Assert (Test-Path -LiteralPath (Join-Path $data 'ci-temoin.txt')) 'donnees effacees'
}

trap { try { Show-State } catch { Write-Host "etat illisible : $_" }; break }

# 1. Installation neuve, dossier avec espaces, accent et lettre cyrillique.
$dir = Join-Path $env:RUNNER_TEMP "Winlestia essai $([char]0xE9) $([char]0x418)"
Invoke-Setup $Setup "/S /D=$dir"
Assert-Installed $dir

# 2. Reparation : un fichier livre abime, un autre supprime.
$damaged = Join-Path $dir 'Glass-v5\Winlestia.Files.exe'
$removed = Join-Path $dir 'Glass-v5\cli\winlestia.exe'
$before = @((Get-FileHash -LiteralPath $damaged).Hash, (Get-FileHash -LiteralPath $removed).Hash)
Set-Content -LiteralPath $damaged -Value 'abime'
Remove-Item -LiteralPath $removed -Force
Invoke-Setup $Setup "--silent --repair /D=$dir"
Assert ((Get-FileHash -LiteralPath $damaged).Hash -eq $before[0]) 'fichier abime non repare'
Assert ((Get-FileHash -LiteralPath $removed).Hash -eq $before[1]) 'fichier supprime non remis'

Uninstall-AndCheck $dir

# 3. Mise a jour depuis la 1.0.4. Son installateur n'a pas de mode silencieux (verifie au tag v1.0.4) : sa disposition est
# reconstituee (memes cles, tache et raccourci), avec son vrai exe, telecharge et verifie, comme desinstalleur.
$headers = @{ 'User-Agent' = 'winlestia-ci'; Accept = 'application/vnd.github+json' }
if ($env:GH_TOKEN) { $headers.Authorization = "Bearer $env:GH_TOKEN" }
$release = Invoke-RestMethod -Uri 'https://api.github.com/repos/lilidoxdev/winlestia/releases/tags/v1.0.4' -Headers $headers
$asset = @($release.assets | Where-Object { $_.name -eq 'WinlestiaSetup.exe' })
Assert ($asset.Count -eq 1) 'asset 1.0.4 introuvable'
$digest = [string]$asset[0].digest
Assert ($digest -like 'sha256:*') 'empreinte 1.0.4 non publiee par l API'
$public = Join-Path $env:RUNNER_TEMP 'WinlestiaSetup-1.0.4.exe'
Invoke-WebRequest -Uri $asset[0].browser_download_url -OutFile $public -Headers @{ 'User-Agent' = 'winlestia-ci' }
Assert ((Get-FileHash -LiteralPath $public).Hash -eq $digest.Substring(7)) 'empreinte 1.0.4 differente'

$old = Join-Path $env:LOCALAPPDATA 'Programs\Winlestia'
foreach ($d in 'Glass-v5', 'Caelestia-Windows', 'Setup') { New-Item -ItemType Directory -Force -Path (Join-Path $old $d) | Out-Null }
foreach ($f in 'Glass-v5\Winlestia.exe', 'Glass-v5\ancien-104.dll', 'Caelestia-Windows\ancien_104.py') {
    Set-Content -LiteralPath (Join-Path $old $f) -Value '1.0.4'
}
Copy-Item -LiteralPath $public (Join-Path $old 'Setup\WinlestiaSetup.exe')
New-Item -Path $uninstallKey -Force | Out-Null
$values = @{ DisplayName = 'Winlestia'; DisplayVersion = '1.0.4'; Publisher = 'dj'; InstallLocation = $old
    UninstallString = "`"$old\Setup\WinlestiaSetup.exe`" --uninstall" }
foreach ($v in $values.GetEnumerator()) { Set-ItemProperty -LiteralPath $uninstallKey -Name $v.Key -Value $v.Value }
schtasks /create /tn WinlestiaShell /tr "\`"$old\Glass-v5\Winlestia.exe\`" --qt-shell" /sc onlogon /f | Out-Null
Assert ($LASTEXITCODE -eq 0) 'tache 1.0.4 non creee'
# La 1.0.4 posait toujours ses trois raccourcis du menu Demarrer (Core/Install.cs au tag v1.0.4).
$shell104 = New-Object -ComObject WScript.Shell
foreach ($l in @(@($desktopLink, 'Glass-v5\Winlestia.exe'), @((Join-Path $menu 'Winlestia.lnk'), 'Glass-v5\Winlestia.exe'),
        @((Join-Path $menu 'Ancien nom 1.0.4.lnk'), 'Setup\WinlestiaSetup.exe'))) {
    $link = $shell104.CreateShortcut($l[0])
    $link.TargetPath = Join-Path $old $l[1]
    $link.Save()
}
New-Item -ItemType Directory -Force -Path $data | Out-Null
Set-Content -LiteralPath (Join-Path $data 'preferences-glass.json') -Value '{"ReplaceTaskbar": false, "CiTemoin": 104}'

Invoke-Setup $Setup '/S'
Assert-Installed $old
Assert (-not (Test-Path -LiteralPath (Join-Path $menu 'Ancien nom 1.0.4.lnk'))) 'ancien raccourci garde'
foreach ($f in 'Glass-v5\ancien-104.dll', 'Caelestia-Windows\ancien_104.py') {
    Assert (-not (Test-Path -LiteralPath (Join-Path $old $f))) "ancien fichier 1.0.4 restant : $f"
}
Assert ((Get-FileHash -LiteralPath (Join-Path $old 'Setup\WinlestiaSetup.exe')).Hash -ne $digest.Substring(7)) 'ancien desinstalleur garde'
$prefs = Get-Content -LiteralPath (Join-Path $data 'preferences-glass.json') -Raw | ConvertFrom-Json
Assert ($prefs.CiTemoin -eq 104 -and $prefs.ReplaceTaskbar -eq $false) 'preferences 1.0.4 perdues'

Uninstall-AndCheck $old
Write-Host 'Installateur : installation, reparation, mise a jour 1.0.4 et desinstallation verifiees.'
