param(
    [ValidateSet('fast', 'unity', 'all')]
    [string]$Layer = 'fast'
)

# Two test layers (G1-6).
#   fast  = pure .NET + NUnit, ~2 s, run on every change
#   unity = Unity Test Framework, slow but covers engine-side integration
# Both compile the SAME sources under Assets/, so they cannot drift.
# ASCII-only on purpose: Windows PowerShell 5.1 reads UTF-8 without BOM as ANSI
# and mangles non-ASCII string literals, which breaks parsing.

$ErrorActionPreference = 'Continue'

$dotnet = 'E:\dotnet\sdk10\dotnet.exe'
$unity  = 'E:\Unity\Editors\6000.3.30f1\Editor\Unity.exe'
$proj   = 'E:\Unity\Projects\DSH-Mecha'
$csproj = Join-Path $proj 'Tests\PureDotnet\DSH.Simulation.Tests.csproj'

function Run-Fast {
    Write-Host '=== pure .NET tests (fast) ===' -ForegroundColor Cyan
    if (-not (Test-Path $dotnet)) { Write-Host "dotnet not found: $dotnet" -ForegroundColor Red; return 1 }
    if (-not (Test-Path $csproj)) { Write-Host "project not found: $csproj" -ForegroundColor Red; return 1 }

    $sw = [Diagnostics.Stopwatch]::StartNew()
    & $dotnet test $csproj --nologo --verbosity minimal
    $code = $LASTEXITCODE
    $sw.Stop()

    if ($code -eq 0) {
        Write-Host ('PASS in {0:N2}s' -f $sw.Elapsed.TotalSeconds) -ForegroundColor Green
    } else {
        Write-Host ('FAIL exit={0} in {1:N2}s' -f $code, $sw.Elapsed.TotalSeconds) -ForegroundColor Red
    }
    return $code
}

function Run-Unity {
    Write-Host '=== Unity EditMode tests (unity) ===' -ForegroundColor Cyan
    if (-not (Test-Path $unity)) { Write-Host "Unity not found: $unity" -ForegroundColor Red; return 1 }

    $log = 'E:\Unity\run-tests.log'
    $res = 'E:\Unity\test-results.xml'
    Remove-Item $log, $res -Force -ErrorAction SilentlyContinue

    $sw = [Diagnostics.Stopwatch]::StartNew()
    $args = @(
        '-batchmode', '-nographics',
        '-projectPath', $proj,
        '-runTests', '-testPlatform', 'EditMode',
        '-testResults', $res,
        '-logFile', $log
    )
    $proc = Start-Process -FilePath $unity -ArgumentList $args -PassThru -WindowStyle Hidden
    $null = $proc.WaitForExit(900000)
    $sw.Stop()

    $errs = Select-String -Path $log -Pattern 'error CS' -ErrorAction SilentlyContinue
    if ($errs) {
        Write-Host ('compile errors: {0}' -f $errs.Count) -ForegroundColor Red
        $errs | Select-Object -First 20 | ForEach-Object { Write-Host ('  ' + $_.Line.Trim()) }
        return 1
    }

    if (Test-Path $res) {
        [xml]$x = Get-Content $res
        $r = $x.'test-run'
        Write-Host ('total={0} passed={1} failed={2} result={3}' -f $r.total, $r.passed, $r.failed, $r.result)
    }

    if ($proc.ExitCode -eq 0) {
        Write-Host ('PASS in {0:N1}s' -f $sw.Elapsed.TotalSeconds) -ForegroundColor Green
    } else {
        Write-Host ('FAIL exit={0}' -f $proc.ExitCode) -ForegroundColor Red
    }
    return $proc.ExitCode
}

$code = 0
if ($Layer -eq 'fast' -or $Layer -eq 'all') { $code = Run-Fast }
if ($Layer -eq 'unity' -or $Layer -eq 'all') {
    $c2 = Run-Unity
    if ($c2 -ne 0) { $code = $c2 }
}

exit $code
