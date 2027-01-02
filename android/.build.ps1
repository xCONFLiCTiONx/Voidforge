param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",
    [switch]$Install,
    [switch]$Launch,
    [switch]$Run,
    [string]$Device,
    [switch]$Clean,
    [switch]$Help
)

if ($Help) {
    Write-Host @'
Usage: .\.build.ps1 [options]
  Build/deploy script for Voidforge (android)

  -Configuration <Release|Debug>   Build configuration (default: Release)
  -Install                         Install after building
  -Launch                          Launch after install
  -Run                             Install/launch after build
  -Device <string>                 Target ADB device serial
  -Clean                           Clean build artifacts first
  -Help                            Show this help
'@
    return
}

Clear-Host

$ErrorActionPreference = "Stop"

if ($Run) {
    $Install = $true
    $Launch = $true
}

$Root = $PSScriptRoot
Push-Location $Root

try {
    Write-Host "=== Voidforge Android Build ($Configuration) ===" -ForegroundColor DarkYellow

    $Gradlew = Join-Path $Root "gradlew.bat"
    if (-not (Test-Path $Gradlew)) {
        throw "gradlew.bat not found in $Root"
    }

    Remove-Item Env:\ANDROID_PREFS_ROOT -ErrorAction SilentlyContinue
    if (-not $env:ANDROID_USER_HOME) { $env:ANDROID_USER_HOME = "$HOME\.android" }
    $tasks = @()
    if ($Clean) { $tasks += "clean" }
    $tasks += "testDebugUnitTest"
    if ($Configuration -eq "Release") {
        $tasks += "assembleRelease"
        $apkPath = Join-Path $Root "app\build\outputs\apk\release\app-release.apk"
    } else {
        $tasks += "assembleDebug"
        $apkPath = Join-Path $Root "app\build\outputs\apk\debug\app-debug.apk"
    }

    Write-Host "Running Gradle tasks: $($tasks -join ' ')" -ForegroundColor Cyan
    & $Gradlew @tasks --console=plain --no-daemon
    if ($LASTEXITCODE -ne 0) {
        throw "Gradle build failed with exit code $LASTEXITCODE"
    }

    if (-not (Test-Path $apkPath)) {
        throw "Expected APK artifact not found at: $apkPath"
    }

    $apkInfo = Get-Item $apkPath
    $sizeMb = [Math]::Round($apkInfo.Length / 1MB, 2)
    Write-Host "Build succeeded! APK: $apkPath ($sizeMb MB)" -ForegroundColor Green

    # Check ADB devices for optional/automatic install & launch
    $adb = Get-Command adb -ErrorAction SilentlyContinue
    if ($adb) {
        $rawDevices = & adb devices | Select-Object -Skip 1 | Where-Object { $_ -match "\tdevice$" }
        $connectedSerials = @($rawDevices | ForEach-Object { ($_ -split "\t")[0].Trim() })

        if ($Install -or $Launch) {
            $targetSerial = $Device
            if (-not $targetSerial) {
                if ($connectedSerials.Count -eq 0) {
                    Write-Host "No connected Android device or emulator found for install/launch." -ForegroundColor Yellow
                    exit 0
                }
                $targetSerial = $connectedSerials[0]
            }

            if ($Install) {
                Write-Host "Installing APK on device $targetSerial..." -ForegroundColor Cyan
                & adb -s $targetSerial install -r $apkPath
                if ($LASTEXITCODE -ne 0) { throw "adb install failed with exit code $LASTEXITCODE" }
                Write-Host "Installed successfully." -ForegroundColor Green
            }

            if ($Launch) {
                Write-Host "Launching Voidforge on $targetSerial..." -ForegroundColor Cyan
                & adb -s $targetSerial shell am start -n "com.voidforge.game/.MainActivity"
                if ($LASTEXITCODE -ne 0) { throw "adb am start failed with exit code $LASTEXITCODE" }
                Write-Host "Launched successfully." -ForegroundColor Green
            }
        } elseif ($connectedSerials.Count -gt 0) {
            Write-Host "Tip: Connected device detected ($($connectedSerials[0])). Run '.\.build.ps1 -Run' to install and launch." -ForegroundColor DarkGray
        }
    }
} finally {
    Pop-Location
}
