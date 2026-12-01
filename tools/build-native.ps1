# Build all Winlestia native helpers with the installed x64 MSVC toolchain.
# Safe to run from a normal PowerShell session; no system shell/taskbar settings are changed.
[CmdletBinding()]
param(
    [switch]$InitializeOnly
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$backend = Join-Path $repoRoot 'src\backend'
$native = Join-Path $backend 'native'
$programFilesX86 = [Environment]::GetFolderPath('ProgramFilesX86')
$vswhere = Join-Path $programFilesX86 'Microsoft Visual Studio\Installer\vswhere.exe'

if (-not (Test-Path $vswhere)) {
    throw "vswhere.exe not found: $vswhere"
}

$vsInstall = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if ([string]::IsNullOrWhiteSpace($vsInstall)) {
    throw 'MSVC x64 tools are not installed. Add Desktop development with C++ and MSVC x64/x86 build tools in Visual Studio Installer.'
}
$vsInstall = $vsInstall.Trim()

# Make CMake/Ninja discoverable outside a Developer PowerShell session.
$toolDirectories = @(
    (Join-Path $vsInstall 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin'),
    (Join-Path $vsInstall 'Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja')
)
foreach ($directory in $toolDirectories) {
    if ((Test-Path $directory) -and (($env:PATH -split ';') -notcontains $directory)) {
        $env:PATH = "$directory;$env:PATH"
    }
}

if (-not (Get-Command cl.exe -ErrorAction SilentlyContinue)) {
    $vcvars = Join-Path $vsInstall 'VC\Auxiliary\Build\vcvars64.bat'
    if (-not (Test-Path $vcvars)) {
        throw "MSVC environment script not found: $vcvars"
    }

    # Import vcvars64.bat's environment into this PowerShell process.
    $command = 'call "{0}" >nul && set' -f $vcvars
    $environmentLines = & $env:ComSpec /d /c $command
    if ($LASTEXITCODE -ne 0) {
        throw "vcvars64.bat failed with exit code $LASTEXITCODE."
    }

    foreach ($line in $environmentLines) {
        $separator = $line.IndexOf('=')
        if ($separator -le 0) {
            continue
        }

        $name = $line.Substring(0, $separator)
        if ($name -notmatch '^[A-Za-z_][A-Za-z0-9_]*$') {
            continue
        }
        Set-Item -Path "Env:$name" -Value $line.Substring($separator + 1)
    }
}

if (-not (Get-Command cl.exe -ErrorAction SilentlyContinue)) {
    throw 'cl.exe is still unavailable after loading the Visual Studio x64 environment.'
}
if (-not (Get-Command cmake.exe -ErrorAction SilentlyContinue)) {
    throw 'cmake.exe was not found. Add C++ CMake tools for Windows in Visual Studio Installer.'
}

if ($InitializeOnly) {
    # Do not execute cl.exe here: PowerShell 7 may treat the compiler's stderr version banner
    # as a terminating native-command error when ErrorActionPreference is Stop.
    $compiler = Get-Command cl.exe -ErrorAction Stop
    $cmakeCommand = Get-Command cmake.exe -ErrorAction Stop
    Write-Host "MSVC compiler: $($compiler.Source)" -ForegroundColor Green
    Write-Host "CMake: $($cmakeCommand.Source)" -ForegroundColor Green
    return
}

New-Item -ItemType Directory -Force -Path $native | Out-Null

$buildScripts = @(
    'build-backdrop.cmd',
    'build-process-audio.cmd',
    'build-rescue.cmd',
    'build-taskbar-rescue.cmd'
)

foreach ($script in $buildScripts) {
    $scriptPath = Join-Path $backend $script
    if (-not (Test-Path $scriptPath)) {
        throw "Native build script not found: $scriptPath"
    }

    Write-Host "Building $script ..." -ForegroundColor Cyan
    & $env:ComSpec /d /c ('"{0}"' -f $scriptPath)
    if ($LASTEXITCODE -ne 0) {
        throw "Native build failed: $script (exit code $LASTEXITCODE)."
    }
}

# Three helpers are emitted into src/backend; ProcessAudio.dll is emitted into native/.
foreach ($file in @(
    'GlassBackdrop.dll',
    'SECOURS_BUREAU.exe',
    'RETABLIR_BARRE_WINDOWS.exe'
)) {
    $source = Join-Path $backend $file
    if (Test-Path $source) {
        Move-Item -LiteralPath $source -Destination (Join-Path $native $file) -Force
    }
}

$required = @(
    'GlassBackdrop.dll',
    'ProcessAudio.dll',
    'SECOURS_BUREAU.exe',
    'RETABLIR_BARRE_WINDOWS.exe'
)
$missing = @($required | Where-Object { -not (Test-Path (Join-Path $native $_)) })
if ($missing.Count -gt 0) {
    throw "Native build incomplete. Missing: $($missing -join ', '). See src/backend/native/README.md."
}

Get-ChildItem $native -File |
    Where-Object { $_.Name -in $required } |
    Select-Object Name, Length, LastWriteTime |
    Format-Table -AutoSize

Write-Host 'All native helpers built successfully.' -ForegroundColor Green
