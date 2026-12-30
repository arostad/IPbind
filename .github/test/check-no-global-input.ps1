# Guard (Standards v0.1.64 / gilfoyle H1): WPF UIA tests must never inject global
# keyboard, mouse, or clipboard input (SetCursorPos, mouse_event, SendInput, SendKeys, Clipboard).
param(
  [string]$ScriptPath = (Join-Path $PSScriptRoot 'run-wpf-uia.ps1')
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $ScriptPath)) {
  Write-Host "FAIL guard target missing: $ScriptPath"
  exit 1
}
$lines = Get-Content $ScriptPath
$banned = @(
  @{ Name = 'SetCursorPos'; Pattern = '\bSetCursorPos\b' },
  @{ Name = 'mouse_event';  Pattern = '\bmouse_event\b' },
  @{ Name = 'SendInput';    Pattern = '\bSendInput\b' },
  @{ Name = 'SendKeys';     Pattern = '\bSendKeys\b' },
  @{ Name = 'Clipboard';    Pattern = '\bClipboard\b' }
)
$hits = @()
for ($i = 0; $i -lt $lines.Count; $i++) {
  $line = $lines[$i]
  if ($line -match '^\s*#') { continue }
  foreach ($b in $banned) {
    if ($line -match $b.Pattern) {
      $hits += "line $($i + 1): $($b.Name): $($line.Trim())"
    }
  }
}
if ($hits.Count -gt 0) {
  foreach ($h in $hits) { Write-Host "FAIL global input API forbidden in UIA script: $h" }
  exit 1
}
Write-Host "PASS no-global-input guard: 0 banned APIs in $ScriptPath"
exit 0
