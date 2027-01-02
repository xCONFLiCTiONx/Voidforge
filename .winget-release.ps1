param(
    [string]$Version,
    [switch]$SkipBuild,
    [switch]$Help
)

if ($Help) {
    Write-Host @'
Usage: .\.winget-release.ps1 [options]
  Publish Winget/GitHub release for Voidforge

  -Version <string>                Target version (e.g. 1.2.3)
  -SkipBuild                       Use existing build output
  -Help                            Show this help
'@
    return
}

Clear-Host
$ErrorActionPreference = "Stop"

$RepoRoot = $PSScriptRoot
$WindowsDir = Join-Path $RepoRoot "windows"
$CsprojPath = Join-Path $WindowsDir "Voidforge.csproj"
$GradlePath = Join-Path $RepoRoot "android\app\build.gradle.kts"
$InstallerScript = Join-Path $WindowsDir ".build-installer.ps1"
$InstallerExe = Join-Path $WindowsDir "Voidforge-Setup.exe"
$ApkPath = Join-Path $RepoRoot "android\app\build\outputs\apk\release\app-release.apk"

Write-Host "=== Voidforge Release & Winget Publisher ===" -ForegroundColor DarkYellow

# 1. Read current Windows & Android versions
$csprojText = Get-Content -Path $CsprojPath -Raw
if ($csprojText -notmatch '<Version>([^<]+)</Version>') {
    Write-Error "Could not find <Version> in $CsprojPath"
    exit 1
}
$winVersion = $Matches[1].Trim()

$gradleText = Get-Content -Path $GradlePath -Raw
if ($gradleText -notmatch 'versionName\s*=\s*"([^"]+)"') {
    Write-Error "Could not find versionName in $GradlePath"
    exit 1
}
$androidVersion = $Matches[1].Trim()

if ($gradleText -notmatch 'versionCode\s*=\s*(\d+)') {
    Write-Error "Could not find versionCode in $GradlePath"
    exit 1
}
$androidVersionCode = [int]$Matches[1]

Write-Host "Current Windows version : $winVersion" -ForegroundColor Cyan
Write-Host "Current Android version : $androidVersion (versionCode $androidVersionCode)" -ForegroundColor Cyan

$versionsAligned = ($winVersion -eq $androidVersion)
if (-not $versionsAligned) {
    Write-Warning "Windows ($winVersion) and Android ($androidVersion) versions are NOT aligned! They will be synced."
}

# Pick the higher version as the baseline
$baseVersion = $winVersion
try {
    if ([version]$androidVersion -gt [version]$winVersion) { $baseVersion = $androidVersion }
} catch { }

# Compute suggested next patch version (e.g. 1.0.18 -> 1.0.19)
$nextVersion = $baseVersion
if ($baseVersion -match '^(\d+)\.(\d+)\.(\d+)$') {
    $nextVersion = "$($Matches[1]).$($Matches[2]).$([int]$Matches[3] + 1)"
}

$didBump = $false
if (-not $Version) {
    Write-Host ""
    $bumpInput = (Read-Host "Bump version from $baseVersion? [y = $nextVersion | n = keep $baseVersion | or type custom e.g. 1.1.0]").Trim()
    if ($bumpInput -match '^[Yy]$' -or $bumpInput -eq '') {
        if ($bumpInput -match '^[Yy]$') {
            $Version = $nextVersion
            $didBump = $true
        } else {
            $Version = $baseVersion
        }
    } elseif ($bumpInput -match '^[Nn]$') {
        $Version = $baseVersion
    } elseif ($bumpInput -match '^\d+\.\d+\.\d+$') {
        $Version = $bumpInput
        $didBump = ($Version -ne $baseVersion)
    } else {
        Write-Error "Invalid version input '$bumpInput'. Use y, n, or a SemVer like 1.0.19."
        exit 1
    }
} else {
    $didBump = ($Version -ne $baseVersion)
}

# Align/update both Windows & Android if bumped or out of sync
if ($winVersion -ne $Version) {
    $csprojText = $csprojText -replace '<Version>[^<]+</Version>', "<Version>$Version</Version>"
    Set-Content -Path $CsprojPath -Value $csprojText -NoNewline -Encoding UTF8
    Write-Host "Updated Windows Voidforge.csproj -> $Version" -ForegroundColor Green
}

if ($androidVersion -ne $Version -or $didBump) {
    $newVersionCode = if ($didBump) { $androidVersionCode + 1 } else { $androidVersionCode }
    $gradleText = $gradleText -replace 'versionName\s*=\s*"[^"]+"', "versionName = `"$Version`""
    $gradleText = $gradleText -replace 'versionCode\s*=\s*\d+', "versionCode = $newVersionCode"
    Set-Content -Path $GradlePath -Value $gradleText -NoNewline -Encoding UTF8
    Write-Host "Updated Android build.gradle.kts -> $Version (versionCode $newVersionCode)" -ForegroundColor Green
}

Write-Host "Target Version (aligned): $Version" -ForegroundColor Cyan

# 2. Build Release + Installer
if (-not $SkipBuild) {
    Write-Host "`nBuilding Release app and Windows installer..." -ForegroundColor Cyan
    & $InstallerScript -RebuildApp
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

if (-not (Test-Path $InstallerExe)) {
    Write-Error "Installer not found at $InstallerExe"
    exit 1
}

$sha256 = (Get-FileHash -Path $InstallerExe -Algorithm SHA256).Hash.ToUpperInvariant()
Write-Host "`nInstaller ready: $InstallerExe" -ForegroundColor Green
Write-Host "SHA256: $sha256" -ForegroundColor DarkGray

# 3. Ensure GitHub Release exists (winget downloads Voidforge-Setup.exe from GitHub Releases)
$releaseExists = $false
gh release view $Version --repo xCONFLiCTiONx/Voidforge *> $null
if ($LASTEXITCODE -eq 0) {
    $releaseExists = $true
    Write-Host "`nGitHub Release '$Version' already exists." -ForegroundColor Green
} else {
    Write-Host "`nGitHub Release '$Version' does not exist yet." -ForegroundColor Yellow
    $ghAnswer = Read-Host "Create GitHub Release '$Version' and upload Voidforge-Setup.exe now? (y/n)"
    if ($ghAnswer -match '^[Yy]') {
        $uploadFiles = @($InstallerExe)
        if (Test-Path $ApkPath) {
            $uploadFiles += $ApkPath
            Write-Host "Also attaching Android APK: $ApkPath" -ForegroundColor DarkGray
        }
        gh release create $Version @uploadFiles `
            --repo xCONFLiCTiONx/Voidforge `
            --title "Voidforge $Version" `
            --generate-notes
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        $releaseExists = $true
        Write-Host "GitHub Release '$Version' published." -ForegroundColor Green
    } else {
        Write-Host "Skipping GitHub Release creation. (Winget requires the installer URL to be live on GitHub first.)" -ForegroundColor Yellow
    }
}

# 4. Ask before submitting to winget
Write-Host ""
$wingetAnswer = Read-Host "Ready to submit Voidforge v$Version to winget (microsoft/winget-pkgs)? (y/n)"
if ($wingetAnswer -notmatch '^[Yy]') {
    Write-Host "Winget submission skipped. Build is ready whenever you are." -ForegroundColor Yellow
    exit 0
}

if (-not $releaseExists) {
    Write-Error "Cannot submit to winget because GitHub Release '$Version' does not exist yet."
    exit 1
}

# Verify the uploaded GitHub release asset hash matches local installer
$remoteDigest = gh release view $Version --repo xCONFLiCTiONx/Voidforge --json assets --jq '.assets[] | select(.name=="Voidforge-Setup.exe") | .digest'
if ($remoteDigest -and $remoteDigest -match '^sha256:([a-fA-F0-9]+)$') {
    $remoteSha = $Matches[1].ToUpperInvariant()
    if ($remoteSha -ne $sha256) {
        Write-Warning "Local Voidforge-Setup.exe SHA256 differs from the uploaded GitHub Release asset."
        $uploadOverwrite = Read-Host "Re-upload local Voidforge-Setup.exe to GitHub Release '$Version' (--clobber)? (y/n)"
        if ($uploadOverwrite -match '^[Yy]') {
            gh release upload $Version $InstallerExe --repo xCONFLiCTiONx/Voidforge --clobber
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        } else {
            $sha256 = $remoteSha
            Write-Host "Using GitHub Release asset SHA256: $sha256" -ForegroundColor DarkGray
        }
    }
}

# 5. Generate winget manifests
$manifestDir = Join-Path $env:TEMP "winget-voidforge-$Version"
if (Test-Path $manifestDir) { Remove-Item $manifestDir -Recurse -Force }
New-Item -ItemType Directory -Path $manifestDir | Out-Null

$releaseDate = (Get-Date).ToString("yyyy-MM-dd")
$installerUrl = "https://github.com/xCONFLiCTiONx/Voidforge/releases/download/$Version/Voidforge-Setup.exe"

$versionYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.1.28.0.schema.json

PackageIdentifier: xCONFLiCTiONx.Voidforge
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: 1.28.0
"@

$installerYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.1.28.0.schema.json

PackageIdentifier: xCONFLiCTiONx.Voidforge
PackageVersion: $Version
InstallerType: inno
Scope: user
UpgradeBehavior: install
ReleaseDate: $releaseDate
AppsAndFeaturesEntries:
- DisplayName: Voidforge version $Version
  DisplayVersion: $Version
  Publisher: xCONFLiCTiONx
  ProductCode: '{8F4E29A1-5C74-4D1B-9F0E-7C1A6D8B4E32}_is1'
  InstallerType: inno
Installers:
- Architecture: x64
  InstallerUrl: $installerUrl
  InstallerSha256: $sha256
ManifestType: installer
ManifestVersion: 1.28.0
"@

$localeYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.1.28.0.schema.json

PackageIdentifier: xCONFLiCTiONx.Voidforge
PackageVersion: $Version
PackageLocale: en-US
Publisher: xCONFLiCTiONx
PublisherUrl: https://github.com/xCONFLiCTiONx
PublisherSupportUrl: https://github.com/xCONFLiCTiONx/Voidforge/issues
PackageName: Voidforge
PackageUrl: https://github.com/xCONFLiCTiONx/Voidforge
License: GPL-3.0
LicenseUrl: https://github.com/xCONFLiCTiONx/Voidforge/blob/main/LICENSE
ShortDescription: A 3D deep-space mining, combat, industry, and sector-conquest sandbox game.
Description: |-
  Voidforge is a cross-platform 3D deep-space mining, combat, industry, and sector-conquest sandbox featuring a native Windows OpenGL 4.6 client. Mine asteroid belts and subzero ice fields, hunt pirate anomalies, scan hidden relic vaults, breach Alien Space (Xenorift), deploy passive moon extractors, manufacture ships from refined minerals, command Capital Dreadnoughts, and conquer sector sovereignty.
Tags:
- game
- space
- sandbox
- mining
- combat
- opengl
- 3d
ReleaseNotesUrl: https://github.com/xCONFLiCTiONx/Voidforge/releases/tag/$Version
ManifestType: defaultLocale
ManifestVersion: 1.28.0
"@

$files = @{
    "xCONFLiCTiONx.Voidforge.yaml"              = $versionYaml
    "xCONFLiCTiONx.Voidforge.installer.yaml"    = $installerYaml
    "xCONFLiCTiONx.Voidforge.locale.en-US.yaml" = $localeYaml
}

foreach ($kv in $files.GetEnumerator()) {
    Set-Content -Path (Join-Path $manifestDir $kv.Key) -Value $kv.Value -Encoding UTF8
}

# 6. Validate locally with winget
Write-Host "`nValidating manifests with winget..." -ForegroundColor Cyan
winget validate --manifest $manifestDir
if ($LASTEXITCODE -ne 0) {
    Write-Error "winget manifest validation failed."
    exit $LASTEXITCODE
}

# 7. Sync fork, create branch, upload manifests, and open PR
Write-Host "`nSyncing xCONFLiCTiONx/winget-pkgs fork..." -ForegroundColor Cyan
gh repo sync xCONFLiCTiONx/winget-pkgs --branch master
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$baseSha = gh api repos/xCONFLiCTiONx/winget-pkgs/git/ref/heads/master --jq '.object.sha'
$branch = "xCONFLiCTiONx.Voidforge-$Version"

Write-Host "Creating branch '$branch'..." -ForegroundColor Cyan
gh api repos/xCONFLiCTiONx/winget-pkgs/git/refs -f ref="refs/heads/$branch" -f sha="$baseSha" | Out-Null

foreach ($name in $files.Keys) {
    $bytes = [System.IO.File]::ReadAllBytes((Join-Path $manifestDir $name))
    $b64 = [Convert]::ToBase64String($bytes)
    $repoPath = "manifests/x/xCONFLiCTiONx/Voidforge/$Version/$name"
    gh api --method PUT "repos/xCONFLiCTiONx/winget-pkgs/contents/$repoPath" `
        -f message="Update xCONFLiCTiONx.Voidforge to $Version ($name)" `
        -f content="$b64" `
        -f branch="$branch" | Out-Null
    Write-Host "Uploaded $repoPath" -ForegroundColor DarkGray
}

Write-Host "`nOpening Pull Request on microsoft/winget-pkgs..." -ForegroundColor Cyan
$prUrl = gh pr create --repo microsoft/winget-pkgs `
    --head "xCONFLiCTiONx:$branch" `
    --base master `
    --title "New version: xCONFLiCTiONx.Voidforge version $Version" `
    --body "Updates Voidforge to v$Version (Windows x64 Inno Setup installer).`n`n- [x] Have you signed the [Contributor License Agreement](https://cla.opensource.microsoft.com/microsoft/winget-pkgs)?`n- [x] Have you verified the manifest with ``winget validate --manifest``?"

Write-Host "`nDone! Winget PR created: $prUrl" -ForegroundColor Green
