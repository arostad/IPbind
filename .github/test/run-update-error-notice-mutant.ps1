# 2.3.165 (RC pass list item 3): mutation check for run-update-error-notice.ps1.
# Builds a mutant exe with the app-side read of update-error.txt removed (the
# ShowUpdateFailedNoticeIfNeeded call at startup), with the real Build-Exe.ps1
# in a scratch copy, and requires the notice test to FAIL on it with the
# "dialog appeared" check. Throws if the mutation anchor is missing or the mutant
# is byte-identical to the real exe. Run elevated; the repo root is found from
# this script's folder, so the current folder does not matter.
param(
  [Parameter(Mandatory = $true)][string]$RealExe,
  [ValidateSet('prod', 'beta')][string]$Channel = 'beta'
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
. (Join-Path $PSScriptRoot 'TestScratch.ps1')
$work = New-IPbindScratchDir -Name 'notice-mutant'
foreach ($f in 'Build-Exe.ps1', 'app.manifest', 'app.ico', 'app-beta.ico') { Copy-Item (Join-Path $root $f) $work }
New-Item -ItemType Directory -Force (Join-Path $work 'installer') | Out-Null
Copy-Item (Join-Path $root 'installer\privacy*.txt') (Join-Path $work 'installer')
# Beta 2.3.167b is the WPF app: Build-Exe.ps1 -Channel beta needs the wpf sources/themes and app-beta.manifest.
if (Test-Path (Join-Path $root 'wpf')) { Copy-Item -Recurse (Join-Path $root 'wpf') (Join-Path $work 'wpf') }
if (Test-Path (Join-Path $root 'app-beta.manifest')) { Copy-Item (Join-Path $root 'app-beta.manifest') $work }
# The Beta WPF app reads update-error.txt in StartupNoticeCoordinator; the WinForms
# path (prod) reads it in ShowUpdateFailedNoticeIfNeeded. Mutate whichever the channel uses.
$coord = Join-Path $root 'wpf\Services\StartupNoticeCoordinator.cs'
if ($Channel -eq 'beta' -and (Test-Path $coord)) {
  $src = [IO.File]::ReadAllText($coord)
  $find = 'UpdateErrorNotice.Take(exeDirectory)'
  $n = ([regex]::Matches($src, [regex]::Escape($find))).Count
  if ($n -ne 1) { throw "mutant no-app-read: expected exactly one '$find' in StartupNoticeCoordinator.cs, found $n" }
  $dst = Join-Path $work 'wpf\Services\StartupNoticeCoordinator.cs'
  [IO.File]::WriteAllText($dst, $src.Replace($find, '(string)null /* mutant: no app-side read */'))
  Copy-Item (Join-Path $root 'IPbind.cs') (Join-Path $work 'IPbind.cs')
} else {
  $src = [IO.File]::ReadAllText((Join-Path $root 'IPbind.cs'))
  $find = 'ShowUpdateFailedNoticeIfNeeded();'
  $n = ([regex]::Matches($src, [regex]::Escape($find))).Count
  if ($n -ne 1) { throw "mutant no-app-read: expected exactly one '$find' in IPbind.cs, found $n" }
  [IO.File]::WriteAllText((Join-Path $work 'IPbind.cs'), $src.Replace($find, '/* mutant: no app-side read */'))
}
& powershell -NoProfile -File (Join-Path $work 'Build-Exe.ps1') -Channel $Channel
$mutant = Join-Path $work 'IPbind.exe'
if (-not (Test-Path $mutant)) { throw 'mutant no-app-read: build failed' }
if ((Get-FileHash $mutant).Hash -eq (Get-FileHash $RealExe).Hash) { throw 'mutant no-app-read: byte-identical to the real exe' }
$out = Join-Path $work 'test'
& powershell -NoProfile -File (Join-Path $PSScriptRoot 'run-update-error-notice.ps1') -ExePath $mutant -Out $out
$code = $LASTEXITCODE
$report = Join-Path $out 'update-error-notice.txt'
$killed = ($code -eq 1) -and (Test-Path $report) -and (Select-String -Path $report -SimpleMatch "Update failed' dialog appeared" -Quiet) -and (Select-String -Path $report -Pattern '^\[[^\]]+\] FAIL: launch 1: the .* dialog appeared' -Quiet)
if ($killed) { Write-Host "MUTANT KILLED: no-app-read (notice test exit $code)"; Write-Host 'NOTICE MUTATION CHECK: PASS'; exit 0 }
Write-Host "MUTANT SURVIVED: no-app-read (notice test exit $code)"
Write-Host 'NOTICE MUTATION CHECK: FAIL'
exit 1
