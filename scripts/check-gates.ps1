# Static architecture and public-repo gate checks (C1 / C2 / C3 / §5.7).
# ASCII-only on purpose for Windows PowerShell 5.1 compatibility.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$simDir = Join-Path $root 'Assets\_Project\Runtime\Simulation'
$violations = New-Object System.Collections.Generic.List[string]

function Strip-InlineComment([string]$line) {
    $idx = $line.IndexOf('//')
    if ($idx -ge 0) { return $line.Substring(0, $idx) }
    return $line
}

if (-not (Test-Path -LiteralPath $simDir)) {
    Write-Error "Simulation directory not found: $simDir"
    exit 1
}

$simFiles = Get-ChildItem -LiteralPath $simDir -Recurse -Filter '*.cs' -File
foreach ($file in $simFiles) {
    $rel = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
    $isMechMath = ($file.Name -eq 'MechMath.cs')
    $lines = Get-Content -LiteralPath $file.FullName
    $inBlockComment = $false

    for ($i = 0; $i -lt $lines.Count; $i++) {
        $raw = $lines[$i]
        $trimmed = $raw.Trim()

        if ($inBlockComment) {
            if ($trimmed.Contains('*/')) { $inBlockComment = $false }
            continue
        }
        if ($trimmed.StartsWith('/*')) {
            if (-not $trimmed.Contains('*/')) { $inBlockComment = $true }
            continue
        }
        if ($trimmed.StartsWith('//') -or $trimmed.StartsWith('*')) { continue }

        $code = Strip-InlineComment $raw
        $lineNo = $i + 1

        # C1: No UnityEngine in Simulation layer
        if ($code -match '\busing\s+UnityEngine\b' -or $code -match '\bUnityEngine\.') {
            $violations.Add("${rel}:${lineNo}: [C1] UnityEngine reference in Simulation layer")
        }

        # C2: No float dt / deltaTime in Simulation layer
        if ($code -match '\bdeltaTime\b' -or $code -match '\b(float|double)\s+dt\b') {
            $violations.Add("${rel}:${lineNo}: [C2] deltaTime or float dt in Simulation layer")
        }

        # C3: Math must go through MechMath (except inside MechMath.cs itself)
        if (-not $isMechMath) {
            if ($code -match '\bMathf\.') {
                $violations.Add("${rel}:${lineNo}: [C3] Mathf usage outside MechMath")
            }
            if ($code -match '(?<![A-Za-z0-9_])(System\.)?Math\.') {
                $violations.Add("${rel}:${lineNo}: [C3] Raw Math.* usage outside MechMath")
            }
        }
    }
}

# §5.7: Public repo privacy & binary guard (only when git is available)
$gitCmd = Get-Command git -ErrorAction SilentlyContinue
if ($null -ne $gitCmd) {
    Push-Location $root
    try {
        $tracked = & git -c safe.directory="$($root.Replace('\', '/'))" ls-files 2>$null
        if ($LASTEXITCODE -eq 0) {
            foreach ($path in $tracked) {
                if ($path -match '^docs/REF-.*\.md$') {
                    $violations.Add("${path}: [5.7] Private reference doc must not be tracked")
                }
                if ($path -match '^docs/captures/.*\.(mp4|mov|mkv)$') {
                    $violations.Add("${path}: [5.7] Capture video must not be tracked")
                }
            }
        }
    } finally {
        Pop-Location
    }
}

if ($violations.Count -gt 0) {
    Write-Host "[gates] FAILED ($($violations.Count) violation(s)):" -ForegroundColor Red
    foreach ($v in $violations) { Write-Host "  $v" -ForegroundColor Red }
    exit 1
}

Write-Host "[gates] PASS (C1/C2/C3/privacy, $($simFiles.Count) simulation files scanned)" -ForegroundColor Green
exit 0
