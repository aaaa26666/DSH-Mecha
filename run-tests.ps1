param(
    [ValidateSet('fast', 'unity', 'all')]
    [string]$Layer = 'fast'
)

$ErrorActionPreference = 'Stop'
$proj = $PSScriptRoot
$dotnet = 'E:\dotnet\sdk10\dotnet.exe'
$unity = 'E:\Unity\Editors\6000.3.30f1\Editor\Unity.exe'
$failed = $false

if ($Layer -in 'fast', 'all') {
    $csproj = Join-Path $proj 'Tests\PureDotnet\DSH.Simulation.Tests.csproj'
    & $dotnet test $csproj --nologo --verbosity minimal
    if ($LASTEXITCODE -ne 0) { $failed = $true }
}

if ($Layer -in 'unity', 'all') {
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
if ($failed) { exit 1 }
exit 0
