<#
.SYNOPSIS
    Builds the MMTerminal release: a self-contained publish, the portable .zip and the installer.

.EXAMPLE
    .\build.ps1                    # same version as the project file (rebuild)
    .\build.ps1 -Bump patch        # 0.9.0 -> 0.9.1, saved to the project file, then build
    .\build.ps1 -Bump minor        # 1.1.07 -> 1.2.01 (a new line starts at 01)
    .\build.ps1 -Version 1.0.0     # set an exact version (also saved)
    .\build.ps1 -SkipInstaller     # portable only (no Inno Setup needed)

.NOTES
    Versioning: the single source is <Version> in src\MMTerminal\MMTerminal.csproj (major.minor.patch).
    Every build is also stamped with "+yyyyMMdd[.commit]" (the InformationalVersion shown in "Sobre").
    Outputs in .\artifacts:
      MMTerminal-<ver>-portable.zip   unzip anywhere and run; data stays in the Data folder beside the exe
      MMTerminal-<ver>-setup.exe      per-user installer (no admin), Start menu entry, uninstaller;
                                      installing a newer one over an older one upgrades it
    Neither needs .NET on the target machine (the runtime is embedded). WebView2 ships with Windows 11.
#>
param(
    [string]$Version,
    [ValidateSet('major', 'minor', 'patch')]
    [string]$Bump,
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'src\MMTerminal\MMTerminal.csproj'
$artifacts = Join-Path $root 'artifacts'
$publish = Join-Path $artifacts 'publish'

# --- Version: read, optionally bump or set, and write back so the project file stays the source of truth.
# Read/write as UTF-8 explicitly: Windows PowerShell would otherwise read the BOM-less project as ANSI and mangle non-ASCII (©).
$utf8 = New-Object System.Text.UTF8Encoding($false)
$projectText = [IO.File]::ReadAllText($project, $utf8)
if ($projectText -notmatch '<Version>(\d+)\.(\d+)\.(\d+)</Version>') { throw 'Não achei <Version>x.y.z</Version> em MMTerminal.csproj' }
$current = "$($Matches[1]).$($Matches[2]).$($Matches[3])"
if ($Version -and $Bump) { throw 'Use -Version ou -Bump, não os dois.' }
if ($Bump) {
    $major, $minor, $patch = [int]$Matches[1], [int]$Matches[2], [int]$Matches[3]
    switch ($Bump) {
        # A new major/minor starts at patch 01 (v1.2.01), the first build of that line.
        'major' { $major++; $minor = 0; $patch = 1 }
        'minor' { $minor++; $patch = 1 }
        'patch' { $patch++ }
    }
    $Version = "$major.$minor.$patch"
}
if (-not $Version) { $Version = $current }
# Accept the display form too ("v1.1.10", "1.1.09") and store it numerically (1.1.10 / 1.1.9).
if ($Version -notmatch '^v?(\d+)\.(\d+)\.(\d+)$') { throw "Versão inválida '$Version' (use major.minor.patch, ex.: 1.1.10 ou v1.1.10)" }
$Version = "$([int]$Matches[1]).$([int]$Matches[2]).$([int]$Matches[3])"
# How versions are shown everywhere (window, file names, installer): v1.1.09 — patch always two digits.
$parts = $Version.Split('.')
$DisplayVersion = 'v{0}.{1}.{2:00}' -f [int]$parts[0], [int]$parts[1], [int]$parts[2]
if ($Version -ne $current) {
    $projectText = $projectText -replace '<Version>\d+\.\d+\.\d+</Version>', "<Version>$Version</Version>"
    [IO.File]::WriteAllText($project, $projectText, $utf8)
    $cp = $current.Split('.')
    Write-Host ("Versão: v{0}.{1}.{2:00} -> $DisplayVersion (gravada em MMTerminal.csproj)" -f [int]$cp[0], [int]$cp[1], [int]$cp[2]) -ForegroundColor Yellow
}

$stamp = Get-Date -Format 'yyyyMMdd'
$commit = $null
if (Get-Command git -ErrorAction SilentlyContinue) {
    # Windows PowerShell turns git's stderr into a terminating error under 'Stop'; relax it for these calls
    # (a repo without commits yet is normal and simply gets no commit in the stamp).
    $commit = & {
        $ErrorActionPreference = 'Continue'
        $hash = git -C $root rev-parse --short HEAD 2>$null
        if ($LASTEXITCODE -ne 0 -or -not $hash) { return $null }
        $dirty = git -C $root status --porcelain 2>$null
        if ($dirty) { "$hash-dirty" } else { "$hash" }   # -dirty = built with uncommitted changes
    }
}
$informational = if ($commit) { "$Version+$stamp.$commit" } else { "$Version+$stamp" }
Write-Host "MMTerminal $DisplayVersion ($informational)" -ForegroundColor Cyan

# 1. Self-contained single-file publish (Web\ and Tools\ stay as loose files next to the exe).
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:Version=$Version -p:InformationalVersion=$informational `
    -p:IncludeSourceRevisionInInformationalVersion=false -o $publish -nologo -v minimal
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falhou ($LASTEXITCODE)" }

# Only the build being made stays in artifacts\: drop the packages of earlier versions — after the publish worked,
# so a failed build never leaves you without an installer.
Get-ChildItem $artifacts -Filter 'MMTerminal-v*' | Where-Object { $_.Name -notlike "MMTerminal-$DisplayVersion-*" } | ForEach-Object {
    Write-Host "Removendo artefato antigo: $($_.Name)" -ForegroundColor DarkGray
    Remove-Item $_.FullName -Recurse -Force
}

# 2. Portable: the same files plus portable.flag, which moves every writable path into .\Data.
$portableName = "MMTerminal-$DisplayVersion-portable"
$portableDir = Join-Path $artifacts $portableName
$portableZip = "$portableDir.zip"
if (Test-Path $portableDir) { Remove-Item $portableDir -Recurse -Force }
Copy-Item $publish $portableDir -Recurse
Set-Content (Join-Path $portableDir 'portable.flag') 'Este arquivo faz o MMTerminal guardar sessões, cofre e configurações na pasta Data ao lado do .exe.' -Encoding utf8
if (Test-Path $portableZip) { Remove-Item $portableZip -Force }
Compress-Archive -Path (Join-Path $portableDir '*') -DestinationPath $portableZip -CompressionLevel Optimal
Remove-Item $portableDir -Recurse -Force
Write-Host "Portable:   $portableZip" -ForegroundColor Green

# 3. Installer.
if (-not $SkipInstaller) {
    $iscc = @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup 6 não encontrado. Instale com: winget install JRSoftware.InnoSetup --scope user (ou use -SkipInstaller).' }

    & $iscc /Q "/DAppVersion=$Version" "/DDisplayVersion=$DisplayVersion" "/DSourceDir=$publish" (Join-Path $root 'installer\MMTerminal.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup falhou ($LASTEXITCODE)" }
    Write-Host "Instalador: $(Join-Path $artifacts "MMTerminal-$DisplayVersion-setup.exe")" -ForegroundColor Green
}

# 4. The publish folder was only the raw material of the zip and the installer: artifacts\ keeps just those two.
Remove-Item $publish -Recurse -Force
