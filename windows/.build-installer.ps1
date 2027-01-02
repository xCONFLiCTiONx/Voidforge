param(
    [switch]$RebuildApp,
    [switch]$Install,
    [string]$OutputDir = $PSScriptRoot,
    [switch]$Help
)

if ($Help) {
    Write-Host @'
Usage: .\.build-installer.ps1 [options]
  Build Inno Setup installer for Voidforge (windows)

  -RebuildApp                      Rebuild app before packaging installer
  -Install                         Install after building
  -OutputDir <string>              Output directory
  -Help                            Show this help
'@
    return
}

Clear-Host

$ErrorActionPreference = "Stop"
$ProjectRoot = $PSScriptRoot
$DeployDir = Join-Path $env:LOCALAPPDATA "xPrograms\Voidforge"
$InstallerExe = Join-Path $OutputDir "Voidforge-Setup.exe"

Write-Host "=== Voidforge Installer Build ===" -ForegroundColor DarkYellow

if ($RebuildApp -or -not (Test-Path (Join-Path $DeployDir "Voidforge.exe"))) {
    & (Join-Path $ProjectRoot ".build.ps1") -Configuration Release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

$iscc = @(
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) {
    Write-Error "Inno Setup 6 (ISCC.exe) not found."
    exit 1
}

$issPath = Join-Path $env:TEMP "Voidforge-installer.iss"
$iconPath = Join-Path $ProjectRoot "Assets\icon.ico"

[xml]$csproj = Get-Content (Join-Path $ProjectRoot "Voidforge.csproj")
$appVersion = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
if (-not $appVersion) { $appVersion = "1.0.0" }

$issContent = @"
[Setup]
AppId={{8F4E29A1-5C74-4D1B-9F0E-7C1A6D8B4E32}
AppName=Voidforge
AppVersion=$appVersion
AppPublisher=xCONFLiCTiONx
DefaultDirName={localappdata}\xPrograms\Voidforge
DefaultGroupName=Voidforge
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=$OutputDir
OutputBaseFilename=Voidforge-Setup
SetupIconFile=$iconPath
UninstallDisplayIcon={app}\Voidforge.exe
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Tasks]
Name: "desktopicon"; Description: "Create a &Desktop shortcut"; GroupDescription: "Additional icons:"

[Files]
Source: "$DeployDir\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Voidforge"; Filename: "{app}\Voidforge.exe"; IconFilename: "{app}\icon.ico"
Name: "{autodesktop}\Voidforge"; Filename: "{app}\Voidforge.exe"; IconFilename: "{app}\icon.ico"; Tasks: desktopicon

[InstallDelete]
Type: filesandordirs; Name: "{autoprograms}\Voidforge"

[Registry]
Root: HKCU; Subkey: "Software\xPrograms\Voidforge"; ValueType: string; ValueName: "InstallPath"; ValueData: "{app}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\Voidforge.exe"; ValueType: string; ValueName: ""; ValueData: "{app}\Voidforge.exe"; Flags: uninsdeletekey

[Run]
Filename: "{app}\Voidforge.exe"; Description: "Launch Voidforge"; Flags: nowait postinstall skipifsilent
"@

Set-Content -Path $issPath -Value $issContent -Encoding UTF8

& $iscc $issPath
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not (Test-Path $InstallerExe)) {
    Write-Error "Installer not produced at $InstallerExe"
    exit 1
}

# Sign with local CN=xCONFLiCTiONx certificate if available
$signtool = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
$cert = Get-ChildItem Cert:\CurrentUser\My -ErrorAction SilentlyContinue |
    Where-Object { $_.Subject -like "*CN=xCONFLiCTiONx*" } | Select-Object -First 1

if ($signtool -and $cert) {
    Write-Host "Signing Voidforge-Setup.exe with CN=xCONFLiCTiONx..." -ForegroundColor Cyan
    & $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $InstallerExe
    if ($LASTEXITCODE -ne 0) { Write-Warning "Code signing returned non-zero exit code." }
}

Write-Host "Installer verified: $InstallerExe" -ForegroundColor Green

if ($Install) {
    Start-Process -FilePath $InstallerExe -ArgumentList "/VERYSILENT" -Wait
}
