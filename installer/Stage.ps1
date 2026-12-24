# Étapes de préparation communes à build.ps1 (setup) et Deploy-Local.ps1. À charger par « . ».

# Fusionne un publish secondaire dans le dossier principal : ajoute les fichiers absents et les assemblies
# gérées dont l'AssemblyVersion est strictement supérieure ; Winlestia.Files.* est toujours copié.
function Merge-Publish([string]$Source, [string]$Dest) {
    $srcRoot = (Resolve-Path $Source).Path.TrimEnd('\')
    foreach ($f in Get-ChildItem $srcRoot -Recurse -File) {
        $rel = $f.FullName.Substring($srcRoot.Length).TrimStart('\')
        $target = Join-Path $Dest $rel
        $copy = $false
        if ($f.Name -like 'Winlestia.Files.*' -or -not (Test-Path $target)) { $copy = $true }
        else {
            try {
                $new = [Reflection.AssemblyName]::GetAssemblyName($f.FullName).Version
                $old = [Reflection.AssemblyName]::GetAssemblyName($target).Version
                if ($new -gt $old) { $copy = $true }
            } catch { }  # natif ou illisible : on garde la copie du backend
        }
        if ($copy) {
            New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
            Copy-Item $f.FullName $target -Force
        }
    }
}

# Backend, Fichiers (fusionné), commande winlestia.exe et assistant de capteurs.
function Publish-Winlestia([string]$Root, [string]$GlassDir, [string]$FilesStage, [switch]$NoPdb) {
    $symbols = @(if ($NoPdb) { '-p:DebugType=none'; '-p:DebugSymbols=false' })
    $common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '--nologo')
    # dotnet cherche global.json depuis le dossier courant : hors du dépôt, un autre SDK embarquerait un autre runtime.
    Push-Location -LiteralPath $Root
    try {
        Write-Host '→ Backend .NET 8 (auto-suffisant)' -ForegroundColor Cyan
        dotnet publish (Join-Path $Root 'src\backend\Panneaux.Glass.csproj') @common @symbols `
            -p:PublishSingleFile=false -o $GlassDir
        if ($LASTEXITCODE -ne 0) { throw 'Compilation du backend échouée.' }

        Write-Host '→ Winlestia Fichiers (.NET 8, auto-suffisant)' -ForegroundColor Cyan
        dotnet publish (Join-Path $Root 'src\files\Winlestia.Files.csproj') @common @symbols `
            -p:PublishSingleFile=false -o $FilesStage
        if ($LASTEXITCODE -ne 0) { throw 'Compilation de Winlestia Fichiers échouée.' }
        Merge-Publish $FilesStage $GlassDir
        Remove-Item -Recurse -Force $FilesStage -ErrorAction SilentlyContinue

        # Dans Glass-v5\cli : évite l'écrasement de Winlestia.exe, NTFS ignore la casse.
        Write-Host '→ Commande winlestia.exe (.NET 8, auto-suffisant)' -ForegroundColor Cyan
        # Rognage + mono-fichier ajoutent au verrou des paquets liés au SDK (ILLink) : verrou à part, celui du dépôt reste intact.
        $cliLock = "-p:NuGetLockFilePath=$(Join-Path $Root 'build\cli-publish.lock.json')"
        dotnet publish (Join-Path $Root 'src\cli\winlestia.csproj') @common $cliLock `
            -p:PublishSingleFile=true -p:PublishTrimmed=true `
            -p:EnableCompressionInSingleFile=true -p:DebugType=none -o (Join-Path $GlassDir 'cli')
        if ($LASTEXITCODE -ne 0) { throw 'Compilation de winlestia.exe échouée.' }

        Write-Host '→ Assistant de capteurs (Sensors, sous-dossier de Glass-v5)' -ForegroundColor Cyan
        dotnet publish (Join-Path $Root 'src\sensors\Winlestia.Sensors.csproj') @common @symbols `
            -p:PublishSingleFile=false -o (Join-Path $GlassDir 'Sensors')
        if ($LASTEXITCODE -ne 0) { throw "Compilation de l'assistant de capteurs échouée." }
    }
    finally { Pop-Location }
}

# Fichiers attendus à côté de l'exécutable mais hors du publish, et marqueur du mode Qt.
function Copy-BackendExtras([string]$Root, [string]$GlassDir) {
    Copy-Item (Join-Path $Root 'src\backend\Inventory.ps1') $GlassDir -Force
    Copy-Item (Join-Path $Root 'src\backend\native\*.dll') $GlassDir -Force
    Copy-Item (Join-Path $Root 'src\backend\native\*.exe') $GlassDir -Force
    New-Item -ItemType File -Force -Path (Join-Path $GlassDir 'caelestia.enabled') | Out-Null
}

# Un lancement de test pendant la fabrication laisserait catalogue, journal et réglages
# personnels dans la préparation : ils ne doivent jamais partir ni écraser ceux de l'installation.
function Remove-StageLeaks([string]$Dir, [switch]$Recurse) {
    if (-not (Test-Path $Dir)) { return }
    Get-ChildItem $Dir -File -Force -Recurse:$Recurse | Where-Object {
        $_.Name -in 'catalog.json', 'preferences-glass.json', 'taskbar-session.json', 'taskbar-state.json' -or $_.Name -like '*.log'
    } | Remove-Item -Force
}

function Copy-Frontend([string]$Root, [string]$Dest, [string[]]$ExtraExcludedDirs = @()) {
    $excluded = @('.venv', 'validation-*', 'checkpoint-*', '__pycache__', (Join-Path $Root 'src\frontend\tests')) + $ExtraExcludedDirs
    robocopy (Join-Path $Root 'src\frontend') $Dest /E /R:2 /W:1 /NFL /NDL /NJH /NJS /NP /XD @excluded /XF '*.zip' '*.pyc' |
        Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copie du frontend échouée (robocopy $LASTEXITCODE)." }
    $global:LASTEXITCODE = 0
    # La DLL est produite dans build\ : elle doit finir à côté des modules du frontend (native_glass.default_library).
    Copy-Item -LiteralPath (Join-Path $Root 'build\QtGlassBackdrop.dll') -Destination $Dest -Force
}

function Copy-Terminal([string]$Root, [string]$Dest) {
    New-Item -ItemType Directory -Force -Path $Dest | Out-Null
    foreach ($file in 'Profile.ps1','Banner.ps1','Colors.ps1','ConfigurePackagedCmd.ps1','Configure-Policy.ps1','sync_theme.py',
        'install.py','theme-template.json','winlestia.ico') {
        Copy-Item (Join-Path $Root "src\terminal\$file") $Dest -Force
    }
    foreach ($dir in 'clink','clink-profile') {
        robocopy (Join-Path $Root "src\terminal\$dir") (Join-Path $Dest $dir) /E /R:2 /W:1 /NFL /NDL /NJH /NJS /NP `
            /XF '*.log' '*history*' '*.tmp' 'clink_errorlevel*' | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "Copie du terminal échouée (robocopy $LASTEXITCODE)." }
    }
    $global:LASTEXITCODE = 0
}

function Copy-BuiltinWinjets([string]$Root, [string]$Dest) {
    New-Item -ItemType Directory -Force -Path $Dest | Out-Null
    robocopy (Join-Path $Root 'src\winjets\builtin') $Dest /E /R:2 /W:1 /NFL /NDL /NJH /NJS /NP /XF '*.log' '*.tmp' | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copie des Winjets inclus échouée (robocopy $LASTEXITCODE)." }
    $global:LASTEXITCODE = 0
}

# Empreinte du script de compilation, des scripts qu'il appelle (call "%~dp0...cmd"), de la source et des en-têtes
# locaux qu'elle inclut (#include "...").
function Get-NativeSourceHash([string]$Script, [string]$Source) {
    $pending = New-Object Collections.Queue
    $pending.Enqueue((Get-Item -LiteralPath $Script).FullName)
    $pending.Enqueue((Get-Item -LiteralPath $Source).FullName)
    $seen = @()
    while ($pending.Count) {
        $file = $pending.Dequeue()
        if ($seen -contains $file) { continue }
        $seen += $file
        foreach ($m in Select-String -LiteralPath $file -Pattern '^\s*#\s*include\s+"([^"]+)"', 'call\s+"%~dp0([^"]+\.cmd)"') {
            $next = Join-Path (Split-Path $file -Parent) $m.Matches[0].Groups[1].Value
            if (Test-Path -LiteralPath $next) { $pending.Enqueue((Get-Item -LiteralPath $next).FullName) }
        }
    }
    ($seen | ForEach-Object { (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash }) -join '-'
}

function Test-NativeCurrent([string]$Script, [string]$Source, [string]$Output) {
    $stampFile = "$Output.srchash"
    (Test-Path -LiteralPath $Output) -and (Get-Item -LiteralPath $Output).Length -and (Test-Path -LiteralPath $stampFile) -and
        (Get-Content -LiteralPath $stampFile -Raw).Trim() -eq (Get-NativeSourceHash $Script $Source)
}

# Recompile si le binaire ou son empreinte (<binaire>.srchash) manque ou diffère. L'empreinte est retirée avant de
# compiler : un échec arrête tout et l'ancien binaire ne passera jamais pour à jour.
function Update-Native([string]$Script, [string]$Source, [string]$Output, [string]$Raw) {
    $stampFile = "$Output.srchash"
    $hash = Get-NativeSourceHash $Script $Source
    $name = Split-Path $Output -Leaf
    if (Test-NativeCurrent $Script $Source $Output) {
        Write-Host "-> $name à jour"
        return
    }
    Write-Host "-> $name : compilation" -ForegroundColor Cyan
    Remove-Item -LiteralPath $stampFile -Force -ErrorAction SilentlyContinue
    if ($Raw) { Remove-Item -LiteralPath $Raw -Force -ErrorAction SilentlyContinue }
    & $Script | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Compilation native échouée : $name (code $LASTEXITCODE)." }
    if ($Raw) {
        if (-not (Test-Path -LiteralPath $Raw)) { throw "Composant natif non produit : $name" }
        Move-Item -LiteralPath $Raw -Destination $Output -Force
    }
    if (-not (Test-Path -LiteralPath $Output)) { throw "Composant natif manquant après compilation : $name" }
    Set-Content -LiteralPath $stampFile -Value $hash -Encoding ASCII
}
