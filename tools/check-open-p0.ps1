[CmdletBinding()]
param([string]$Waive = '')

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$ledger = Join-Path $repoRoot 'plans/OPEN-DEFECTS.md'

if (-not (Test-Path -LiteralPath $ledger)) {
    Write-Host "[check-open-p0] BLOCK: required ledger missing at $ledger."
    exit 3
}

$lines = Get-Content -LiteralPath $ledger -Encoding UTF8
$openHeading = '(?i)^##\s+Open\b\s*$'
$openHeadings = @($lines | Where-Object { $_ -match $openHeading })
if ($openHeadings.Count -ne 1) {
    Write-Host "[check-open-p0] BLOCK: ledger must contain exactly one Open section (found $($openHeadings.Count))."
    exit 3
}
$inOpen = $false
$open = @()
$misplaced = @()
foreach ($line in $lines) {
    if ($line -match '^ {0,3}#{1,2}\s+') {
        $inOpen = ($line -match $openHeading)
        continue
    }
    if ($line -match '^\s*-\s*\[\s\]\s+\*\*P[01]\b[^*]*\*\*') {
        if ($inOpen) { $open += $line.Trim() }
        else { $misplaced += $line.Trim() }
    }
}

if ($misplaced.Count -gt 0) {
    Write-Host '[check-open-p0] BLOCK: unchecked P0/P1 entries must be under ## Open.'
    foreach ($entry in $misplaced) { Write-Host "  $entry" }
    exit 3
}

if ($open.Count -eq 0) {
    Write-Host "[check-open-p0] OK: no open P0/P1 in plans/OPEN-DEFECTS.md."
    exit 0
}

Write-Host "[check-open-p0] $($open.Count) OPEN defect(s) in plans/OPEN-DEFECTS.md:"
foreach ($o in $open) { Write-Host "  $o" }

if (-not [string]::IsNullOrWhiteSpace($Waive)) {
    Write-Host ''
    Write-Host "[check-open-p0] WAIVED for this cut: $Waive"
    Write-Host "[check-open-p0] (proceed only if each open item above is genuinely out of THIS cut's scope)"
    exit 0
}

Write-Host ''
Write-Host "[check-open-p0] BLOCK: fix each (set '- [x]' + 'RESOLVED vX.Y.Z' in the ledger)"
Write-Host "[check-open-p0]        or re-run with -Waive '<reason>' to consciously defer them."
exit 2
