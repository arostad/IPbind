# Guard (Standards v0.1.64 / gilfoyle H1, D4): tests must never inject global
# keyboard, mouse, or clipboard input (SetCursorPos, mouse_event, SendInput,
# SendKeys, keybd_event, Clipboard, or moving the cursor via Cursor.Position).
# Default: scan the whole .github/test tree (*.ps1, *.cs, *.psm1).
# -ScriptPath <file>: scan just that file (used by the mutation check).
param(
  [string]$ScriptPath = ''
)
$ErrorActionPreference = 'Stop'
$banned = @(
  @{ Name = 'SetCursorPos';    Pattern = '\bSetCursorPos\b' },
  @{ Name = 'mouse_event';     Pattern = '\bmouse_event\b' },
  @{ Name = 'SendInput';       Pattern = '\bSendInput\b' },
  @{ Name = 'SendKeys';        Pattern = '\bSendKeys\b' },
  @{ Name = 'keybd_event';     Pattern = '\bkeybd_event\b' },
  @{ Name = 'Clipboard';       Pattern = '\bClipboard\b' },
  @{ Name = 'Cursor.Position'; Pattern = '\bCursor\s*\.\s*Position\s*=' }
)
$self = (Resolve-Path $PSCommandPath).Path
if ($ScriptPath) {
  if (-not (Test-Path $ScriptPath)) { Write-Host "FAIL guard target missing: $ScriptPath"; exit 1 }
  $files = @(Get-Item $ScriptPath)
} else {
  $files = @(Get-ChildItem -Path $PSScriptRoot -Recurse -File -Include *.ps1, *.cs, *.psm1 | Where-Object { $_.FullName -ne $self })
}
$hits = @()
foreach ($f in $files) {
  $lines = Get-Content -LiteralPath $f.FullName
  for ($i = 0; $i -lt $lines.Count; $i++) {
    $line = $lines[$i]
    if ($line -match '^\s*(#|//)') { continue }
    foreach ($b in $banned) {
      if ($line -match $b.Pattern) {
        $hits += "$($f.FullName) line $($i + 1): $($b.Name): $($line.Trim())"
      }
    }
  }
}
if ($hits.Count -gt 0) {
  foreach ($h in $hits) { Write-Host "FAIL global input API forbidden in tests: $h" }
  exit 1
}
$scope = if ($ScriptPath) { $ScriptPath } else { "$($files.Count) file(s) under $PSScriptRoot" }
Write-Host "PASS no-global-input guard: 0 banned APIs in $scope"
exit 0
