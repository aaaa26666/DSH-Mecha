# Backup script: push everything to the local mirror on another physical disk.
#
# Why not a remote host: there is no remote repository (single-machine, self-use).
# E: lives on Disk 2, G: lives on Disk 0 -> one disk failing does not kill both.
#
# HONEST LIMITATION: this protects against disk failure and repo corruption,
# NOT against machine loss / theft / fire. For that you need an off-machine copy.
#
# ASCII-only on purpose: Windows PowerShell 5.1 reads UTF-8 without BOM as ANSI
# and breaks on non-ASCII string literals. The mirror path contains non-ASCII
# characters, so it is READ FROM GIT CONFIG instead of being hardcoded here.

$ErrorActionPreference = 'Continue'

$proj = 'E:\Unity\Projects\DSH-Mecha'

Push-Location $proj
try {
    $bare = (git remote get-url backup 2>$null)
    if ([string]::IsNullOrWhiteSpace($bare)) {
        Write-Host 'no "backup" remote configured.' -ForegroundColor Red
        Write-Host 'set it up with: git init --bare <path> ; git remote add backup <path>'
        exit 1
    }
    if (-not (Test-Path $bare)) {
        Write-Host ("mirror path does not exist: {0}" -f $bare) -ForegroundColor Red
        exit 1
    }

    Write-Host ("mirror: {0}" -f $bare) -ForegroundColor Cyan

    $dirty = (git status --porcelain | Measure-Object).Count
    if ($dirty -gt 0) {
        Write-Host ("working tree has {0} uncommitted change(s); only commits are backed up" -f $dirty) -ForegroundColor Yellow
    }

    Write-Host '=== push branches ===' -ForegroundColor Cyan
    git push backup --all
    Write-Host '=== push tags ===' -ForegroundColor Cyan
    git push backup --tags
    Write-Host '=== push LFS objects ===' -ForegroundColor Cyan
    git lfs push --all backup

    Write-Host '=== mirror state ===' -ForegroundColor Cyan
    git -C $bare log --oneline -3
    $sizeMB = [math]::Round(((Get-ChildItem $bare -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 2)
    Write-Host ("mirror size: {0} MB" -f $sizeMB)

    $head = (git rev-parse --short HEAD)
    $mirrorHead = (git -C $bare rev-parse --short main)
    if ($head -eq $mirrorHead) {
        Write-Host ("OK: local HEAD {0} == mirror main" -f $head) -ForegroundColor Green
    } else {
        Write-Host ("MISMATCH: local {0} != mirror {1}" -f $head, $mirrorHead) -ForegroundColor Red
        exit 1
    }
} finally {
    Pop-Location
}
