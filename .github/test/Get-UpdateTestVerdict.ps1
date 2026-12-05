# Verdict for a real in-app update test log (2.3.159, gilfoyle N5).
#
# The real-update harness scripts (real/pub update tests on MateBookX) write one
# line per step: "HH:mm:ss message". 2.3.158's ad-hoc wrapper decided PASS/FAIL
# with an unanchored, case-insensitive search for 'NO UPDATE', which matched the
# harmless step line "no update-error.txt" and printed a false FAIL. A verdict
# must never depend on a substring of free text, so:
#   * a FAIL is only a WHOLE message that is one of the harness's failure
#     markers (case-sensitive, anchored): "FAIL <text>", "NO UPDATE BUTTON",
#     "NO <version> WINDOW" (with or without "(no relaunch)"), "NO About button",
#     "NO About window";
#     2.3.160 (gilfoyle N8): also "update-error.txt: <text>", the harness's line
#     when the app left an update error (the harmless "no update-error.txt" is
#     not a marker);
#   * a PASS needs no failure marker, the closing "done" line, and the line
#     "installed: pv=<version> ..." from the post-update report.
#     -ExpectVersion is required (2.3.160). A log that is empty, cut short or
#     has no "done" is FAIL.
# Exit 0 = PASS, 1 = FAIL. Use it from any wrapper instead of a free-text search.
param(
  [Parameter(Mandatory = $true)][string]$Log,
  [Parameter(Mandatory = $true)][ValidateNotNullOrEmpty()][string]$ExpectVersion
)
$ErrorActionPreference = 'Stop'
$stamp = '^\d\d:\d\d:\d\d '
$failMarkers = @(
  ($stamp + 'FAIL .+$'),
  ($stamp + 'NO UPDATE BUTTON$'),
  ($stamp + 'NO \d+(\.\d+)+b? WINDOW( \(no relaunch\))?$'),
  ($stamp + 'NO About (button|window)$'),
  ($stamp + 'update-error\.txt: ')
)
if (-not (Test-Path -LiteralPath $Log)) { Write-Host "UPDATE TEST FAIL: no log at $Log"; exit 1 }
$lines = @(Get-Content -LiteralPath $Log)
$bad = @()
foreach ($line in $lines) {
  foreach ($m in $failMarkers) {
    if ($line -cmatch $m) { $bad += $line; break }
  }
}
if ($bad.Count -gt 0) { Write-Host ("UPDATE TEST FAIL: " + $bad[0]); exit 1 }
$done = @($lines | Where-Object { $_ -cmatch ($stamp + 'done$') })
if ($done.Count -eq 0) { Write-Host 'UPDATE TEST FAIL: the log has no closing "done" line'; exit 1 }
$want = $stamp + 'installed: pv=' + [regex]::Escape($ExpectVersion) + ' '
$seen = @($lines | Where-Object { $_ -cmatch $want })
if ($seen.Count -eq 0) { Write-Host "UPDATE TEST FAIL: no 'installed: pv=$ExpectVersion' line"; exit 1 }
Write-Host 'UPDATE TEST PASS'
exit 0
