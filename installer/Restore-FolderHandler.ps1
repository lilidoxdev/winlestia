# PowerShell 5.1 / Restore-FolderHandler.ps1 / Filet de desinstallation : rend les dossiers a Windows sans Winlestia.Files.exe.
# Depuis la sauvegarde si elle existe ; sinon ne retire que les valeurs qui pointent vers notre exe. Meme logique que FilesHandler.cs.
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string]$ClassesRoot = 'Software\Classes',
    [string]$Backup = (Join-Path $env:LOCALAPPDATA 'Winlestia\Files\handler-backup.json')
)
$ErrorActionPreference = 'Stop'
if ($ClassesRoot -ne 'Software\Classes' -and -not $ClassesRoot.StartsWith('Software\WinlestiaTest\', [StringComparison]::OrdinalIgnoreCase))
    { throw 'ClassesRoot refuse.' }
$hkcu = [Microsoft.Win32.Registry]::CurrentUser
$verb = 'winlestia'
$saved = $null
if (Test-Path -LiteralPath $Backup) {
    try { $saved = Get-Content -LiteralPath $Backup -Raw -Encoding UTF8 | ConvertFrom-Json
    } catch { $saved = $null } }
$ours = @($Exe) + @(if ($saved -and $saved.Exe) { $saved.Exe }) | ForEach-Object { '"' + $_ + '"' }
function Remove-IfEmpty([string]$Path) {
    $k = $hkcu.OpenSubKey($Path)
    if ($null -eq $k) { return }
    $empty = $k.SubKeyCount -eq 0 -and $k.ValueCount -eq 0
    $k.Close()
    if ($empty) { $hkcu.DeleteSubKey($Path, $false) }
}
$skipped = $false
foreach ($target in 'Directory', 'Drive', 'CompressedFolder') {
    $entry = if ($saved) { $saved.Entries.$target } else { $null }
    $shellPath = $ClassesRoot + '\' + $target + '\shell'
    $shell = $hkcu.OpenSubKey($shellPath, $true)
    if ($null -eq $shell) { continue }
    try {
        $command = $hkcu.OpenSubKey($shellPath + '\' + $verb + '\command')
        $line = if ($command) { [string]$command.GetValue(''); $command.Close() } else { $null }
        # Un verbe 'winlestia' qui lance autre chose n'est pas le notre : on n'y touche pas.
        if ($line -and -not ($ours | Where-Object {
            $line.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) })) { $skipped = $true; continue }
        $has = $shell.GetValueNames() -contains ''
        $mine = $has -and ([string]$shell.GetValue('')) -eq $verb
        if ($entry -and $entry.DefaultExisted -and (-not $has -or $mine)) {
            $kind = if ($entry.DefaultKind -eq 'ExpandString') {
                [Microsoft.Win32.RegistryValueKind]::ExpandString
                } else {
                [Microsoft.Win32.RegistryValueKind]::String }
            $shell.SetValue('', [string]$entry.Default, $kind)
        }
        elseif ($mine) { $shell.DeleteValue('', $false) }
        $shell.DeleteSubKeyTree($verb, $false)
    }
    finally { $shell.Close() }
    if ($entry) {
        if (-not $entry.ShellExisted) { Remove-IfEmpty $shellPath }
        if (-not $entry.ParentExisted) { Remove-IfEmpty ($ClassesRoot + '\' + $target) }
    }
}
# Une cible ignoree garde la sauvegarde : elle pourra encore etre rendue.
if (-not $skipped -and (Test-Path -LiteralPath $Backup)) { Remove-Item -LiteralPath $Backup -Force }
if ($ClassesRoot -eq 'Software\Classes') {
    Add-Type -Namespace Winlestia -Name Shell -MemberDefinition ('[System.Runtime.InteropServices.DllImport("shell32.dll")] ' +
        'public static extern void SHChangeNotify(int e, uint f, System.IntPtr a, System.IntPtr b);')
    [Winlestia.Shell]::SHChangeNotify(0x08000000, 0x3000, [IntPtr]::Zero, [IntPtr]::Zero)
}
