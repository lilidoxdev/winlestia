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
    if ($CheckOnly) {
        # Check the committed lock files without rewriting them. Restore in locked mode
        # fails if a project file and its existing packages.lock.json are out of sync.
        foreach ($project in $projects) {
            Write-Host "Checking NuGet lock: $project" -ForegroundColor Cyan
            dotnet restore $project --locked-mode
            if ($LASTEXITCODE -ne 0) {
                throw "NuGet lock check failed for $project ($LASTEXITCODE)."
            }
        }
        Write-Host 'All NuGet lock files match the project files.' -ForegroundColor Green
    }
    else {
        foreach ($project in $projects) {
            Write-Host "Refreshing NuGet lock: $project" -ForegroundColor Cyan
            dotnet restore $project --force-evaluate
            if ($LASTEXITCODE -ne 0) {
                throw "NuGet restore failed for $project ($LASTEXITCODE)."
            }
        }
    }
}
finally {
    Pop-Location
}
