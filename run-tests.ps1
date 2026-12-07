param(
    [ValidateSet('fast', 'unity', 'all')]
    [string]$Layer = 'fast',
    [switch]$SkipGates,
    [switch]$UpdateMeasure,
    [switch]$CheckSession
)

# ASCII-only on purpose for Windows PowerShell 5.1 compatibility.
$ErrorActionPreference = 'Stop'
$proj = $PSScriptRoot
$unity = 'E:\Unity\Editors\6000.3.30f1\Editor\Unity.exe'
$csproj = Join-Path $proj 'Tests\PureDotnet\DSH.Simulation.Tests.csproj'
$gatesScript = Join-Path $proj 'scripts\check-gates.ps1'

function Resolve-Dotnet {
    if (-not [string]::IsNullOrWhiteSpace($env:DSH_DOTNET) -and (Test-Path -LiteralPath $env:DSH_DOTNET)) {
        return $env:DSH_DOTNET
    }
    $localSdk = 'E:\dotnet\sdk10\dotnet.exe'
    if (Test-Path -LiteralPath $localSdk) { return $localSdk }
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -ne $cmd) { return $cmd.Source }
    throw "dotnet SDK not found in $localSdk or PATH"
}

$dotnet = Resolve-Dotnet
$failed = $false

# Mode 1: Update docs/MEASURE.md directly from pure .NET (no Unity required)
if ($UpdateMeasure) {
    Write-Host '[measure] checking docs/MEASURE.md via pure .NET ...' -ForegroundColor Cyan
    $generated = Join-Path $proj 'Logs\MEASURE.generated.md'
    if (Test-Path -LiteralPath $generated) { Remove-Item -LiteralPath $generated -Force }

    & $dotnet test $csproj --nologo --verbosity minimal --filter "FullyQualifiedName~MeasureTableMatchesTheGenerator"
    if ($LASTEXITCODE -eq 0) {
        Write-Host '[measure] docs/MEASURE.md is already up to date.' -ForegroundColor Green
        exit 0
    }

    if (-not (Test-Path -LiteralPath $generated)) {
        Write-Error '[measure] test failed without producing Logs/MEASURE.generated.md.'
        exit 1
    }

    $target = Join-Path $proj 'docs\MEASURE.md'
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    $content = [System.IO.File]::ReadAllText($generated, $utf8NoBom)
    [System.IO.File]::WriteAllText($target, $content.Replace("`r`n", "`n").TrimEnd() + "`n", $utf8NoBom)
    Write-Host "[measure] updated $target. Re-verifying ..." -ForegroundColor Cyan

    & $dotnet test $csproj --nologo --verbosity minimal --filter "FullyQualifiedName~MeasureTableMatchesTheGenerator"
    if ($LASTEXITCODE -ne 0) { exit 1 }
    Write-Host '[measure] PASS' -ForegroundColor Green
    exit 0
}

# Static architecture & privacy gates (C1/C2/C3/§5.7)
if (-not $SkipGates -and (Test-Path -LiteralPath $gatesScript)) {
    & $gatesScript
    if ($LASTEXITCODE -ne 0) { $failed = $true }
}

if ($Layer -in 'fast', 'all') {
    & $dotnet test $csproj --nologo --verbosity minimal
    if ($LASTEXITCODE -ne 0) { $failed = $true }
}

if ($Layer -in 'unity', 'all') {
    $lockFile = Join-Path $proj 'Temp\UnityLockfile'
    if (Test-Path -LiteralPath $lockFile) {
        Write-Warning "Unity Editor is currently open (Temp/UnityLockfile exists). Close Editor before running headless Unity tests, or run EditMode tests inside Editor."
        $failed = $true
    } else {
        $reports = Join-Path $proj ('Logs\EditMode-' + [Guid]::NewGuid().ToString('N'))
        $null = New-Item -ItemType Directory -Path $reports
        $log = Join-Path $reports 'editor.log'
        $results = Join-Path $reports 'results.xml'
        $arguments = @(
            '-batchmode', '-nographics', '-projectPath', ('"{0}"' -f $proj),
            '-runTests', '-testPlatform', 'EditMode', '-testResults', ('"{0}"' -f $results),
            '-logFile', ('"{0}"' -f $log)
        )
        $proc = Start-Process -FilePath $unity -ArgumentList $arguments -PassThru -WindowStyle Hidden
        if (-not $proc.WaitForExit(900000)) {
            $proc.Kill()
            Write-Warning "Unity timed out. See $log"
            $failed = $true
        } elseif ($proc.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $results)) {
            Write-Warning "Unity exited with code $($proc.ExitCode). See $log"
            $failed = $true
        } else {
            [xml]$xml = Get-Content -Raw -LiteralPath $results
            $run = $xml.'test-run'
            Write-Host "Unity $($run.result), passed=$($run.passed), failed=$($run.failed). $results"
            if ($run.result -ne 'Passed' -or [int]$run.total -lt 1 -or [int]$run.passed -ne [int]$run.total) {
                $failed = $true
            }
        }
    }
}

# Mode 2: Session wrap-up check (§5.6 / C16 / P10)
if ($CheckSession) {
    Write-Host '=== Session Wrap-Up Check (§5.6 / C16 / P10) ===' -ForegroundColor Cyan
    Push-Location $proj
    try {
        $safe = $proj.Replace('\', '/')
        $status = & git -c safe.directory="$safe" status --porcelain
        $dirtyCount = ($status | Measure-Object).Count
        if ($dirtyCount -eq 0) {
            Write-Host '[git] working tree clean.' -ForegroundColor Green
        } else {
            Write-Host "[git] $dirtyCount uncommitted change(s):" -ForegroundColor Yellow
            $status | Select-Object -First 15 | ForEach-Object { Write-Host "  $_" }
            if ($dirtyCount -gt 15) { Write-Host "  ... ($($dirtyCount - 15) more)" }

            $hasLogic = $status | Where-Object { $_ -match 'Assets/_Project/Runtime/Simulation/(?!SimConfig\.cs).*\.cs$' }
            $hasData = $status | Where-Object { $_ -match '(moves\.csv|SimConfig\.cs)$' }
            if ($hasLogic -and $hasData) {
                Write-Host '[C16] NOTICE: both Simulation logic and SimConfig/moves.csv are modified. Split logic vs tuning commits!' -ForegroundColor Yellow
            }
        }

        $bare = (& git -c safe.directory="$safe" remote get-url backup 2>$null)
        if (-not [string]::IsNullOrWhiteSpace($bare) -and (Test-Path -LiteralPath $bare)) {
            $head = (& git -c safe.directory="$safe" rev-parse --short HEAD)
            $mirrorHead = (& git -C $bare rev-parse --short main 2>$null)
            if ($head -eq $mirrorHead) {
                Write-Host "[backup] mirror is in sync ($head)." -ForegroundColor Green
            } else {
                Write-Host "[backup] mirror behind (local $head != mirror $mirrorHead). Run .\backup.ps1" -ForegroundColor Yellow
            }
        }
        Write-Host '[§5.6] Reminder: confirm README.md next-3-lines are current before closing.' -ForegroundColor Cyan
    } finally {
        Pop-Location
    }
}

if ($failed) { exit 1 }
exit 0
