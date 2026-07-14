# ============================================================
#  DeepBridge — Run-Tests.ps1
#  Runs the full unit + integration test suite and produces
#  a colour-coded report.
#
#  Prerequisites : .NET 9 SDK installed
#
#  Usage :
#    .\Run-Tests.ps1                # all tests
#    .\Run-Tests.ps1 -Filter CLAHE # only tests whose name contains "CLAHE"
#    .\Run-Tests.ps1 -Verbose       # show stdout from each test
# ============================================================
param(
    [string]$Filter   = "",
    [switch]$Verbose  = $false,
    [switch]$NoBuild  = $false
)

$ErrorActionPreference = "Stop"
$ProjectRoot = $PSScriptRoot
$TestProject = Join-Path $ProjectRoot "DeepBridge.Tests\DeepBridge.Tests.csproj"
$LogFile     = Join-Path $ProjectRoot "test_results_$(Get-Date -Format 'yyyyMMdd_HHmmss').txt"

# ── Helpers ──────────────────────────────────────────────────
function Write-Banner([string]$msg) {
    $width = 56
    $pad   = [math]::Max(0, $width - $msg.Length)
    Write-Host ""
    Write-Host ("  ╔" + "═" * $width + "╗") -ForegroundColor Cyan
    Write-Host ("  ║  " + $msg + (" " * $pad) + "║") -ForegroundColor Cyan
    Write-Host ("  ╚" + "═" * $width + "╝") -ForegroundColor Cyan
    Write-Host ""
}

function Write-Step([string]$msg) {
    Write-Host "  [>>] $msg" -ForegroundColor Yellow
}

function Write-OK([string]$msg) {
    Write-Host "  [✓]  $msg" -ForegroundColor Green
}

function Write-Fail([string]$msg) {
    Write-Host "  [✗]  $msg" -ForegroundColor Red
}

function Write-Info([string]$msg) {
    Write-Host "  [i]  $msg" -ForegroundColor White
}

# ── Header ───────────────────────────────────────────────────
Write-Banner "DeepBridge - Test Suite"
Write-Info "Project root : $ProjectRoot"
Write-Info "Log file     : $LogFile"
Write-Info "Started at   : $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"

# ── Step 1 : Check .NET 9 ────────────────────────────────────
Write-Step "Checking .NET 9 SDK..."
try {
    $dotnetVersion = (& dotnet --version 2>&1)
    if (-not ($dotnetVersion -match "^9\.")) {
        Write-Fail ".NET $dotnetVersion detected but .NET 9.x is required."
        exit 1
    }
    Write-OK ".NET SDK $dotnetVersion"
} catch {
    Write-Fail ".NET SDK not found. Install from: https://dotnet.microsoft.com/download/dotnet/9.0"
    exit 1
}

# ── Step 2 : Build ───────────────────────────────────────────
if (-not $NoBuild) {
    Write-Step "Building test project..."
    $slnx = Join-Path $ProjectRoot "DeepBridge_Project.slnx"
    & dotnet build $slnx --configuration Debug --verbosity minimal 2>&1 | Tee-Object -FilePath $LogFile
    if ($LASTEXITCODE -ne 0) {
        Write-Fail "Build failed — cannot run tests. Review errors above."
        exit 1
    }
    Write-OK "Build succeeded."
}

# ── Step 3 : Run tests ───────────────────────────────────────
Write-Step "Running tests..."
Write-Host ""

$testArgs = @(
    "test", $TestProject,
    "--no-build",
    "--logger", "console;verbosity=normal",
    "--logger", "trx;LogFileName=$LogFile.trx"
)
if ($Filter -ne "")    { $testArgs += @("--filter", $Filter) }
if ($Verbose)          { $testArgs += @("--", "MSTest.Parallelize.Workers=1") }

$sw = [System.Diagnostics.Stopwatch]::StartNew()
& dotnet @testArgs 2>&1 | Tee-Object -Append -FilePath $LogFile
$exitCode = $LASTEXITCODE
$sw.Stop()

# ── Step 4 : Parse summary from log ──────────────────────────
$logContent = Get-Content $LogFile -Raw -ErrorAction SilentlyContinue
$passed  = 0
$failed  = 0
$skipped = 0

if ($logContent -match "réussite\s*:\s*(\d+)") { $passed  = [int]$Matches[1] }
if ($logContent -match "échec\s*:\s*(\d+)")     { $failed  = [int]$Matches[1] }
if ($logContent -match "ignorée\(s\)\s*:\s*(\d+)") { $skipped = [int]$Matches[1] }

# Fallback for English locale
if ($passed + $failed -eq 0) {
    if ($logContent -match "Passed\s*!\s*-\s*Failed:\s*(\d+),\s*Passed:\s*(\d+)") {
        $failed  = [int]$Matches[1]
        $passed  = [int]$Matches[2]
    }
    if ($logContent -match "passed:\s*(\d+)")  { $passed  = [int]$Matches[1] }
    if ($logContent -match "failed:\s*(\d+)")  { $failed  = [int]$Matches[1] }
    if ($logContent -match "skipped:\s*(\d+)") { $skipped = [int]$Matches[1] }
}

$total = $passed + $failed + $skipped

# ── Step 5 : Print summary ───────────────────────────────────
Write-Host ""
Write-Host "  ════════════════════════════════════════════════════════" -ForegroundColor Cyan
Write-Host "   TEST RESULTS SUMMARY" -ForegroundColor Cyan
Write-Host "  ════════════════════════════════════════════════════════" -ForegroundColor Cyan
Write-Host ""
Write-Host ("  Total   : " + $total) -ForegroundColor White
Write-Host ("  Passed  : " + $passed)  -ForegroundColor Green
if ($failed -gt 0) {
    Write-Host ("  Failed  : " + $failed)  -ForegroundColor Red
} else {
    Write-Host ("  Failed  : " + $failed)  -ForegroundColor Green
}
Write-Host ("  Skipped : " + $skipped) -ForegroundColor Gray
Write-Host ("  Time    : " + [math]::Round($sw.Elapsed.TotalSeconds, 1) + "s") -ForegroundColor White
Write-Host ""

# ── Step 6 : Test group breakdown ────────────────────────────
Write-Host "  ── Expected test groups ──────────────────────────────" -ForegroundColor Cyan
Write-Host ""

$groups = @(
    @{ Name="FrangiFilterTests    ";  Count=10; Desc="Frangi filter + VesselnessProcessor" },
    @{ Name="CLAHEProcessorTests  ";  Count=4;  Desc="Slice-by-slice CLAHE (8×8 tiles)"    },
    @{ Name="PlaqueDetectorTests  ";  Count=4;  Desc="Plaque detection (130-800 HU)"        },
    @{ Name="StenosisQuantifierTests"; Count=5; Desc="NASCET stenosis quantification"       },
    @{ Name="IntegrationTests     ";  Count=1;  Desc="Full synthetic carotid pipeline"      }
)

foreach ($g in $groups) {
    Write-Host ("  " + $g.Name + "  " + $g.Count + " tests   " + $g.Desc) -ForegroundColor Gray
}

Write-Host ""
Write-Host "  ── Expected total: 25 tests ─────────────────────────" -ForegroundColor Cyan
Write-Host ""

# ── Step 7 : Final verdict ───────────────────────────────────
if ($exitCode -eq 0) {
    Write-Host "  ████  ALL TESTS PASSED  ████" -ForegroundColor Green
    Write-Host ""
    Write-Host "  The pipeline is ready for real CTA data." -ForegroundColor White
    Write-Host "  See EXPECTED_RESULTS.md for expected numerical ranges." -ForegroundColor White
} else {
    Write-Host "  ████  SOME TESTS FAILED ($failed/$total)  ████" -ForegroundColor Red
    Write-Host ""
    Write-Host "  Review the log: $LogFile" -ForegroundColor White
    Write-Host "  Common causes:" -ForegroundColor White
    Write-Host "    - .NET version mismatch (need .NET 9)"  -ForegroundColor Gray
    Write-Host "    - Missing fo-dicom package (run: dotnet restore)" -ForegroundColor Gray
    Write-Host "    - Build errors in Processing project" -ForegroundColor Gray
}

Write-Host ""
Write-Info "Full log saved to: $LogFile"
Write-Host ""

exit $exitCode
