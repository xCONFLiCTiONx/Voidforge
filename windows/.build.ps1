param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",
    [switch]$Clean,
    [switch]$Run,
    [switch]$Windowed,
    [switch]$Help
)

if ($Help) {
    Write-Host @'
Usage: .\.build.ps1 [options]
  Build/deploy script for Voidforge (windows)

  -Configuration <Release|Debug>   Build configuration (default: Release)
  -Clean                           Clean build artifacts first
  -Run                             Install/launch after build
  -Windowed                        Launch in windowed mode
  -Help                            Show this help
'@
    return
}

Clear-Host

$ErrorActionPreference = "Stop"
$ProjectRoot = $PSScriptRoot
$Csproj = Join-Path $ProjectRoot "Voidforge.csproj"
$TestProj = Join-Path $ProjectRoot "Tests\Voidforge.Tests.csproj"
$DeployDir = Join-Path $env:LOCALAPPDATA "xPrograms\Voidforge"

Write-Host "=== Voidforge PC Build ($Configuration) ===" -ForegroundColor DarkYellow

# Stop running Voidforge instance if any
Get-Process -Name "Voidforge" -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Host "Stopping running Voidforge (PID $($_.Id))..." -ForegroundColor Yellow
    Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 300
}

if ($Clean) {
    Write-Host "Cleaning previous build outputs..." -ForegroundColor Cyan
    dotnet clean $Csproj -c $Configuration
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Write-Host "Running unit tests..." -ForegroundColor Cyan
dotnet test $TestProj -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if ($Configuration -eq "Release") {
    Write-Host "Publishing Release build to $DeployDir..." -ForegroundColor Cyan
    New-Item -ItemType Directory -Force -Path $DeployDir | Out-Null
    dotnet publish $Csproj -c Release -r win-x64 --self-contained false -o $DeployDir --nologo
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $iconSrc = Join-Path $ProjectRoot "Assets\icon.ico"
    if (Test-Path $iconSrc) {
        Copy-Item -Force $iconSrc (Join-Path $DeployDir "icon.ico")
    }

    $exePath = Join-Path $DeployDir "Voidforge.exe"
    if (-not (Test-Path $exePath)) {
        Write-Error "Expected executable not found at $exePath"
        exit 1
    }
    Write-Host "Build verified: $exePath" -ForegroundColor Green

    if ($Run) {
        Write-Host "Launching Voidforge from $DeployDir..." -ForegroundColor Green
        if ($Windowed) {
            Start-Process -FilePath $exePath -ArgumentList "--windowed" -WorkingDirectory $DeployDir
        } else {
            Start-Process -FilePath $exePath -WorkingDirectory $DeployDir
        }
    }
}
else {
    dotnet build $Csproj -c Debug --nologo
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $exePath = Join-Path $ProjectRoot "bin\Debug\net10.0-windows\win-x64\Voidforge.exe"
    if (-not (Test-Path $exePath)) {
        Write-Error "Expected Debug executable not found at $exePath"
        exit 1
    }
    Write-Host "Debug build verified: $exePath" -ForegroundColor Green
    if ($Run) {
        $argList = if ($Windowed) { @("--windowed") } else { @() }
        Start-Process -FilePath $exePath -ArgumentList $argList
    }
}
