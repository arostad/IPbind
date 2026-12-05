# Proves Get-UpdateTestVerdict.ps1 both ways (2.3.159, gilfoyle N5): a real
# failure can never be masked, and a pass can never read as a fail. Cases run
# against the repo's script, or against -Verdict (the mutation checks pass a
# broken copy and require this script to fail).
param([string]$Verdict)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestScratch.ps1')
if (-not $Verdict) { $Verdict = Join-Path $PSScriptRoot 'Get-UpdateTestVerdict.ps1' }
$work = New-IPbindScratchDir -Name 'verdict'
$script:bad = 0
$good = @(
  '21:57:09 elevated=True',
  '21:58:12 installed: pv=2.3.159b fv=2.3.159.0',
  '21:58:12 update-check.txt=manual',
  '21:58:12 no update-error.txt',
  '21:58:12 about text: no update button here, NO UPDATE in free text, FAIL in free text',
  '21:58:20 done'
)
function Run([string]$name, [string[]]$lines, [string]$ver, [int]$want) {
  $log = Join-Path $work ($name + '.txt')
  Set-Content -LiteralPath $log -Value $lines -Encoding ASCII
  # -NonInteractive: a missing mandatory parameter is an error, never a prompt.
  $args2 = @('-NoProfile', '-NonInteractive', '-File', $Verdict, '-Log', $log)
  if ($ver) { $args2 += @('-ExpectVersion', $ver) }
  # Continue, not Stop, around the call: under Stop, PowerShell 5 turns the child's
  # stderr (the missing-parameter error) into a terminating error here.
  $eap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
  $out = @(& powershell @args2 2>&1 | ForEach-Object { "$_" })
  $code = $LASTEXITCODE
  $ErrorActionPreference = $eap
  $ok = ($code -eq $want)
  # Without -ExpectVersion the script must refuse to start (no verdict line at all),
  # not read the log and print a verdict.
  if (-not $ver -and ($out -join "`n") -cmatch 'UPDATE TEST (PASS|FAIL)') { $ok = $false }
  Write-Host ((&{ if ($ok) { "PASS " } else { "FAIL " } }) + $name + ' (exit ' + $code + ', want ' + $want + '): ' + ($out | Select-Object -Last 1))
  if (-not $ok) { $script:bad++ }
}
try {
  # A pass must read as a pass, even with the old trap strings in harmless lines.
  Run 'pass-with-trap-text' $good '2.3.159b' 0
  # 2.3.160 (N8): -ExpectVersion is required; without it there is no verdict.
  Run 'refuse-without-expect-version' $good '' 1
  # Every real failure marker must read as a fail, whatever else the log says.
  Run 'fail-no-update-button' ($good[0..3] + '21:58:13 NO UPDATE BUTTON' + $good[5]) '2.3.159b' 1
  Run 'fail-no-new-window' ($good[0..3] + '21:58:13 NO 2.3.159b WINDOW (no relaunch)' + $good[5]) '2.3.159b' 1
  Run 'fail-no-old-window' ($good[0..3] + '21:58:13 NO 2.3.158b WINDOW' + $good[5]) '2.3.159b' 1
  Run 'fail-explicit' ($good[0..3] + '21:58:13 FAIL 158b installer hash mismatch' + $good[5]) '2.3.159b' 1
  Run 'fail-no-about' ($good[0..3] + '21:58:13 NO About window' + $good[5]) '2.3.159b' 1
  # 2.3.160 (N8): the harness's line when the app left update-error.txt.
  Run 'fail-update-error-txt' ($good[0..3] + '21:58:13 update-error.txt: installer hash mismatch' + $good[5]) '2.3.159b' 1
  # Cut short, empty or wrong-version logs must not read as a pass.
  Run 'fail-no-done' $good[0..4] '2.3.159b' 1
  Run 'fail-empty' @() '2.3.159b' 1
  Run 'fail-wrong-version' $good '2.3.160b' 1
}
finally {
  for ($i = 0; $i -lt 10; $i++) { try { Remove-Item -LiteralPath $work -Recurse -Force; break } catch { Start-Sleep -Milliseconds 200 } }
}
if ($script:bad -gt 0) { Write-Host "UPDATE VERDICT CHECK: FAIL ($script:bad)"; exit 1 }
Write-Host 'UPDATE VERDICT CHECK: PASS'
exit 0
