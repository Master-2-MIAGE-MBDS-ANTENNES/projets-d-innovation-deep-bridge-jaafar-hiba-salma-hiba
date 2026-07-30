# ============================================================
#  DeepBridge — Run-DeepBridge.ps1
#  Builds and launches the DeepBridge WPF application.
#  Prerequisites : .NET 9 SDK installed (https://dotnet.microsoft.com)
#
#  Usage :
#    .\Run-DeepBridge.ps1
#    .\Run-DeepBridge.ps1 -DicomFolder "C:\MyPatient\CT_Serie"
# ============================================================
param(
    [string]$DicomFolder = ""
)

$ErrorActionPreference = "Stop"
$ProjectRoot = $PSScriptRoot

# ── Helpers ──────────────────────────────────────────────────
function Write-Banner([string]$msg) {
    Write-Host ""
    Write-Host "  ╔══════════════════════════════════════════╗" -ForegroundColor Cyan
    Write-Host ("  ║  " + $msg.PadRight(42) + "║") -ForegroundColor Cyan
    Write-Host "  ╚══════════════════════════════════════════╝" -ForegroundColor Cyan
    Write-Host ""
}

function Write-Step([string]$msg) {
    Write-Host "  [>>] $msg" -ForegroundColor Yellow
}

function Write-OK([string]$msg) {
    Write-Host "  [OK] $msg" -ForegroundColor Green
}

function Write-Fail([string]$msg) {
    Write-Host "  [!!] $msg" -ForegroundColor Red
}

# ── Step 1 : Check prerequisites ─────────────────────────────
Write-Banner "DeepBridge - Startup Script"

Write-Step "Checking .NET 9 SDK..."
try {
    $dotnetVersion = (& dotnet --version 2>&1)
    if (-not ($dotnetVersion -match "^9\.")) {
        Write-Fail "Found .NET $dotnetVersion but .NET 9.x is required."
        Write-Host ""
        Write-Host "  Download .NET 9 SDK from: https://dotnet.microsoft.com/download/dotnet/9.0" -ForegroundColor White
        exit 1
    }
    Write-OK ".NET SDK $dotnetVersion detected."
} catch {
    Write-Fail ".NET SDK not found. Install from: https://dotnet.microsoft.com/download/dotnet/9.0"
    exit 1
}

# ── Step 2 : Verify solution exists ──────────────────────────
Write-Step "Locating solution..."
$slnxPath = Join-Path $ProjectRoot "DeepBridge_Project.slnx"
if (-not (Test-Path $slnxPath)) {
    Write-Fail "Solution file not found at: $slnxPath"
    Write-Host "  Make sure you are running this script from the repository root." -ForegroundColor White
    exit 1
}
Write-OK "Solution found: $slnxPath"

# ── Step 3 : Restore NuGet packages ──────────────────────────
Write-Step "Restoring NuGet packages..."
& dotnet restore $slnxPath --verbosity quiet
if ($LASTEXITCODE -ne 0) { Write-Fail "Restore failed."; exit 1 }
Write-OK "Packages restored."

# ── Step 4 : Build in Release ────────────────────────────────
Write-Step "Building DeepBridge (Release)..."
& dotnet build $slnxPath `
    --configuration Release `
    --no-restore `
    --verbosity minimal
if ($LASTEXITCODE -ne 0) { Write-Fail "Build failed. Check errors above."; exit 1 }
Write-OK "Build succeeded."

# ── Step 5 : Launch the WPF application ──────────────────────
$exePath = Join-Path $ProjectRoot "DeepBridge\bin\Release\net9.0-windows\DeepBridge.exe"
if (-not (Test-Path $exePath)) {
    # Fallback: find in Debug
    $exePath = Join-Path $ProjectRoot "DeepBridge\bin\Debug\net9.0-windows\DeepBridge.exe"
}

if (-not (Test-Path $exePath)) {
    Write-Fail "Executable not found. Attempting dotnet run..."
    $wpfProject = Join-Path $ProjectRoot "DeepBridge\DeepBridge.csproj"
    & dotnet run --project $wpfProject --configuration Release
} else {
    Write-Banner "Launching DeepBridge"
    if ($DicomFolder -ne "" -and (Test-Path $DicomFolder)) {
        Write-Step "Opening DICOM folder: $DicomFolder"
        Start-Process -FilePath $exePath -ArgumentList "`"$DicomFolder`""
    } else {
        Write-Step "Launching app — use File > Open to load a DICOM series."
        Start-Process -FilePath $exePath
    }
    Write-OK "DeepBridge launched. Check the taskbar."
}

Write-Host ""
Write-Host "  === HOW TO TEST WITH REAL DATA ===" -ForegroundColor White
Write-Host ""
Write-Host "  1. Click  [File] > [Open DICOM Folder]" -ForegroundColor Gray
Write-Host "  2. Navigate to your CTA carotid DICOM series folder" -ForegroundColor Gray
Write-Host "  3. Click  [Run Pipeline]" -ForegroundColor Gray
Write-Host "  4. Wait for processing (typically 10-60s depending on volume size)" -ForegroundColor Gray
Write-Host "  5. Read results in the bottom panel (see EXPECTED_RESULTS.md)" -ForegroundColor Gray
Write-Host ""
