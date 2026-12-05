# Backup script: push everything to the local mirror on another physical disk.
#
# Why not a remote host: there is no remote repository (single-machine, self-use).
# E: lives on Disk 2, G: lives on Disk 0 -> one disk failing does not kill both.
#
# HONEST LIMITATION: this protects against disk failure and repo corruption,
# NOT against machine loss / theft / fire. For that you need an off-machine copy.
#
# ASCII-only on purpose: Windows PowerShell 5.1 reads UTF-8 without BOM as ANSI
# and breaks on non-ASCII string literals.

$ErrorActionPreference = 'Continue'

$proj = 'E:\Unity\Projects\DSH-Mecha'
$bare = 'G:\DS项目汇总\_backup\DSH-Mecha.git'

Push-Location $proj
try {
    if (-not (Test-Path $bare)) {
        Write-Host "mirror not found: $bare" -ForegroundColor Red
        Write-Host 'create it with: git init --bare <path> then: git remote add backup <path>'
        exit 1
    }

    $dirty = (git status --porcelain | Measure-Object).Count
    if ($dirty -gt 0) {
        Write-Host "working tree has $dirty uncommitted change(s); committing is your call, backing up commits only" -ForegroundColor Yellow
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
    Write-Host ("mirror: {0}  {1} MB" -f $bare, $sizeMB)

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
