param(
    [string]$Device,
    [switch]$NoLaunch,
    [switch]$Clean,
    [switch]$Help
)

if ($Help) {
    Write-Host @'
Usage: .\.debug.ps1 [options]
  Fast debug build & deploy for Voidforge (android)

  -Device <string>                 Target ADB device serial
  -NoLaunch                        Install without launching
  -Clean                           Clean build artifacts first
  -Help                            Show this help
'@
    return
}

Clear-Host

$ErrorActionPreference = "Stop"
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$Root = $PSScriptRoot
Push-Location $Root

try {
    Write-Host "=== Voidforge Android FAST Debug Build & Deploy ===" -ForegroundColor DarkYellow

    $Gradlew = Join-Path $Root "gradlew.bat"
    if (-not (Test-Path $Gradlew)) {
        throw "gradlew.bat not found in $Root"
    }

    Remove-Item Env:\ANDROID_PREFS_ROOT -ErrorAction SilentlyContinue
    if (-not $env:ANDROID_USER_HOME) { $env:ANDROID_USER_HOME = "$HOME\.android" }

    $tasks = @()
    if ($Clean) { $tasks += "clean" }
    $tasks += "assembleDebug"

    Write-Host "Building fast incremental Debug APK (warm daemon + parallel)..." -ForegroundColor Cyan
    & $Gradlew @tasks --no-watch-fs --parallel --no-build-cache --console=plain -x lint -x test
    if ($LASTEXITCODE -ne 0) {
        throw "Gradle debug build failed with exit code $LASTEXITCODE"
    }

    $apkPath = Join-Path $Root "app\build\outputs\apk\debug\app-debug.apk"
    if (-not (Test-Path $apkPath)) {
        throw "Expected Debug APK not found at: $apkPath"
    }

    $sizeMb = [Math]::Round((Get-Item $apkPath).Length / 1MB, 2)
    Write-Host "Debug APK ready in $([Math]::Round($sw.Elapsed.TotalSeconds, 1))s ($sizeMb MB)" -ForegroundColor Green

    $adb = Get-Command adb -ErrorAction SilentlyContinue
    if (-not $adb) {
        throw "adb not found in PATH. Add Android platform-tools to PATH to auto-install."
    }

    $rawDevices = & adb devices | Select-Object -Skip 1 | Where-Object { $_ -match "\tdevice$" }
    $connectedSerials = @($rawDevices | ForEach-Object { ($_ -split "\t")[0].Trim() })

    $targetSerial = $Device
    if (-not $targetSerial) {
        if ($connectedSerials.Count -eq 0) {
            Write-Host "No connected Android device found. Connect your phone via USB/ADB and re-run." -ForegroundColor Yellow
            exit 0
        }
        $targetSerial = $connectedSerials[0]
    }

    Write-Host "Installing on device $targetSerial..." -ForegroundColor Cyan
    & adb -s $targetSerial install -r -t $apkPath
    if ($LASTEXITCODE -ne 0) {
        throw "adb install failed with exit code $LASTEXITCODE"
    }

    if (-not $NoLaunch) {
        Write-Host "Launching Voidforge on $targetSerial..." -ForegroundColor Cyan
        & adb -s $targetSerial shell am force-stop com.voidforge.game
        & adb -s $targetSerial shell am start -n "com.voidforge.game/.MainActivity"
        if ($LASTEXITCODE -ne 0) {
            throw "adb am start failed with exit code $LASTEXITCODE"
        }
    }

    Write-Host "Done in $([Math]::Round($sw.Elapsed.TotalSeconds, 1))s!" -ForegroundColor Green
} finally {
    Pop-Location
}
