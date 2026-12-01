param(
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$projects = @(
    'src/backend/Panneaux.Glass.csproj',
    'src/files/Winlestia.Files.csproj',
    'src/cli/winlestia.csproj',
    'src/sensors/Winlestia.Sensors.csproj',
    'tests/FolderIcons/FolderIcons.csproj',
    'tests/Winlestia.Tests/Winlestia.Tests.csproj',
    'tests/VsCodeTheme/VsCodeTheme.csproj'
)

Push-Location $root
try {
    foreach ($project in $projects) {
        Write-Host "Refreshing NuGet lock: $project" -ForegroundColor Cyan
        dotnet restore $project --force-evaluate
        if ($LASTEXITCODE -ne 0) {
            throw "NuGet restore failed for $project ($LASTEXITCODE)."
        }
    }

    if ($CheckOnly) {
        $status = git status --porcelain --untracked-files=all -- ':(glob)**/packages.lock.json'
        if ($LASTEXITCODE -ne 0) {
            throw 'Unable to inspect NuGet lock-file status.'
        }
        if ($status) {
            Write-Host $status
            throw 'NuGet lock files are stale or untracked. Run tools/refresh-nuget-locks.ps1 locally and commit every changed packages.lock.json.'
        }
        Write-Host 'All NuGet lock files match the project files.' -ForegroundColor Green
    }
}
finally {
    Pop-Location
}
