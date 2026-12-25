
param(
    [string]$Sha = "",
    [string]$Repo = "PavelLizunov/VPNRouter",
    [int]$MaxWaitSec = 600,
    [int]$PollSec = 30
)

if (-not $Sha) {
    $Sha = (git rev-parse HEAD 2>$null)
}
if (-not $Sha) {
    Write-Host "[watch] No commit SHA — exit." -ForegroundColor Yellow
    exit 0
}

$repoRoot = git rev-parse --show-toplevel 2>$null
if (-not $repoRoot) {
    Write-Host "[watch] Not in a repo — exit." -ForegroundColor Yellow
    exit 0
}

Write-Host "[watch] Monitoring CI for $Sha (max ${MaxWaitSec}s, poll every ${PollSec}s)..." -ForegroundColor Cyan

$start = Get-Date
while (((Get-Date) - $start).TotalSeconds -lt $MaxWaitSec) {
    Start-Sleep -Seconds $PollSec
    $json = gh api "repos/$Repo/commits/$Sha/check-runs" 2>$null | ConvertFrom-Json
    if (-not $json) { continue }

    $testRun = $json.check_runs | Where-Object { $_.name -eq "test" } | Select-Object -First 1
    if (-not $testRun -or $testRun.status -ne "completed") { continue }

    if ($testRun.conclusion -eq "success") {
        Write-Host "[watch] test job GREEN on $Sha — no action needed." -ForegroundColor Green
        exit 0
    }

    Write-Host "[watch] test job FAILURE on $Sha. Inspect logs: $($testRun.html_url)" -ForegroundColor Red
    exit 0
}

Write-Host "[watch] Timeout after ${MaxWaitSec}s without test conclusion. Run manually:" -ForegroundColor Yellow
Write-Host "        pwsh tools/watch-after-push.ps1 -Sha $Sha" -ForegroundColor Yellow
exit 0
