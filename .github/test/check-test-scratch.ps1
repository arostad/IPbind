# Fails if a test harness builds, copies or launches work under %TEMP%.
# Test and mutant exes must live under the repo scratch folder (on MateBookX,
# C:\dev\IPbind\scratch\). The app itself (IPbind.cs) is not scanned.
param()
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$root = (Resolve-Path (Join-Path $here '..\..')).Path
$exclude = @('check-test-scratch.ps1', 'TestScratch.ps1', 'TestScratch.cs')
$pattern = [regex]'(?i)(\$env:TEMP\b|\$env:TMP\b|%TEMP%|%TMP%|\[(?:System\.)?IO\.Path\]::GetTempPath|Path\.GetTempPath|GetTempPath\s*\()'
$hits = @()
Get-ChildItem -Path $here -File | Where-Object {
  $_.Extension -in '.ps1', '.cs' -and $exclude -notcontains $_.Name
} | ForEach-Object {
  $n = 0
  foreach ($line in (Get-Content -LiteralPath $_.FullName)) {
    $n++
    $code = $line
    if ($_.Extension -eq '.ps1') {
      if ($code -match '^\s*#') { continue }
      $code = [regex]::Replace($code, '#(?!\[).*$', '')
    } else {
      if ($code -match '^\s*//') { continue }
      $code = [regex]::Replace($code, '//.*$', '')
    }
    if ($pattern.IsMatch($code)) {
      $rel = $_.FullName.Substring($root.Length).TrimStart('\','/')
      $hits += ('{0}:{1}:{2}' -f $rel, $n, $line.Trim())
    }
  }
}
if ($hits.Count -gt 0) {
  Write-Host 'FAIL test harnesses must not use TEMP or GetTempPath for work dirs or exes:'
  $hits | ForEach-Object { Write-Host "  $_" }
  Write-Host "TEST SCRATCH GUARD: FAIL ($($hits.Count))"
  # throw, not exit: exit inside a script invoked with & would end the caller too.
  throw "TEST SCRATCH GUARD: FAIL ($($hits.Count))"
}
Write-Host 'PASS no harness script references TEMP or GetTempPath for exes or work dirs'
Write-Host 'TEST SCRATCH GUARD: PASS'
