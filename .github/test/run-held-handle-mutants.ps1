# 2.3.164 (C1, RC pass list item 3): mutation check for run-held-handle-upgrade.ps1.
# Builds mutant installers from installer\IPbind.iss with the C1 fix broken and
# requires the held-handle test to FAIL on the matching check:
#   no-restore: DeinitializeSetup never copies the backup back (C1 present-exe check).
#   no-backup:  a failed backup does not abort, so a later failed replace loses the exe.
#   restore-without-flag: DeinitializeSetup restores even when this run did not
#     make a backup, so a leftover .update-backup would overwrite the exe on a
#     cancel before ssInstall (stale-abort check).
#   no-notice (2.3.165, RC item 3): the update-failed notice is never shown or
#     logged, so the restore case's notice check must fail.
#   no-restore-fail-notice (R1): the restore-failed notice is never given.
#   app-switch-ignored (R3): /IPBINDAPPSHOWSUPDATEERROR is ignored, so the
#     installer still gives its notice when the app will show it.
# Throws if a mutation anchor is missing, so a refactor of the .iss cannot turn
# a mutant into a silent no-op. Run from the repo root.
param(
  [Parameter(Mandatory = $true)][string]$ExePath,
  [Parameter(Mandatory = $true)][string]$RealInstaller,
  [ValidateSet('prod', 'beta')][string]$Channel = 'prod',
  [string]$InstallDir = ''
)
$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
. (Join-Path $PSScriptRoot 'TestScratch.ps1')
$iss = Join-Path $root 'installer\IPbind.iss'
$text = [IO.File]::ReadAllText($iss)
$mutants = [ordered]@{
  'no-restore'            = @{ Find = 'if CopyFile(UpdBackup, UpdExe, False) then'; Replace = 'if False then'; Cases = 'restore'; Fail = 'FAIL: restore: an exe is present after the failed update (C1)' }
  'no-backup'             = @{ Find = 'if not TryBackupExistingExe then'; Replace = 'if False then'; Cases = 'restore'; Fail = 'FAIL: restore: an exe is present after the failed update (C1)' }
  'no-notice'             = @{ Find = '  Notice := UpdateFailedNoticeText;'; Replace = '  Exit;'; Cases = 'restore'; Fail = 'FAIL: restore: setup log has the update-failed notice (RC item 3)' }
  'no-restore-fail-notice' = @{ Find = '  Notice := RestoreFailedNoticeText;'; Replace = '  Exit;'; Cases = 'restore-fail'; Fail = 'FAIL: restore-fail: setup log has the restore-failed notice with the backup path (R1)' }
  'app-switch-ignored'    = @{ Find = "if CmdLineParamExists('/IPBINDAPPSHOWSUPDATEERROR') then"; Replace = 'if False then'; Cases = 'app-shows'; Fail = 'FAIL: app-shows: the installer does not give its notice when the app will show it (R3)' }
  'restore-without-flag'  = @{ Find = 'if not UpdBackupMade then'; Replace = 'if False then'; Cases = 'stale-abort'; Fail = 'FAIL: stale-abort: the exe was not replaced by the stale backup' }
}
$survivors = @()
foreach ($name in $mutants.Keys) {
  $spec = $mutants[$name]
  $n = ([regex]::Matches($text, [regex]::Escape($spec.Find))).Count
  if ($n -ne 1) { throw "mutant ${name}: expected exactly one '$($spec.Find)' in IPbind.iss, found $n" }
  $mutantIss = Join-Path $root "installer\IPbind-mutant-c1-$name.iss"
  [IO.File]::WriteAllText($mutantIss, $text.Replace($spec.Find, $spec.Replace))
  $out = New-IPbindScratchDir -Name "c1-mutant-$name"
  try {
    & powershell -NoProfile -File (Join-Path $root 'Build-Installer.ps1') -Channel $Channel -ExePath $ExePath -OutputDirectory $out -IssFile $mutantIss
    if ($LASTEXITCODE -ne 0) { throw "mutant $name installer build failed ($LASTEXITCODE)" }
  } finally {
    Remove-Item -Force -ErrorAction SilentlyContinue $mutantIss
  }
  $built = @(Get-ChildItem $out -Filter 'IPbind-Installer-v*.exe')
  if ($built.Count -ne 1) { throw "mutant ${name}: expected one installer in $out, found $($built.Count)" }
  $mutantExe = Join-Path $out "mutant-c1-$name.exe"
  Move-Item -Force $built[0].FullName $mutantExe
  if ((Get-FileHash $mutantExe).Hash -eq (Get-FileHash $RealInstaller).Hash) { throw "mutant ${name}: byte-identical to the real installer (the mutation was not compiled)" }
  $testOut = Join-Path $out 'test'
  $ta = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'run-held-handle-upgrade.ps1'), '-Installer', $mutantExe, '-Channel', $Channel, '-Cases', $spec.Cases, '-Out', $testOut)
  if ($InstallDir) { $ta += @('-InstallDir', $InstallDir) }
  & powershell @ta
  $code = $LASTEXITCODE
  $report = Join-Path $testOut 'held-handle-upgrade.txt'
  $killed = ($code -ne 0) -and (Test-Path $report) -and (Select-String -Path $report -SimpleMatch $spec.Fail -Quiet)
  if ($killed) { Write-Host "MUTANT KILLED: c1-$name (held-handle test exit $code, $($spec.Cases) check failed)" }
  else { Write-Host "MUTANT SURVIVED: c1-$name (held-handle test exit $code)"; $survivors += $name }
}
if ($survivors.Count -gt 0) { Write-Host "C1 MUTATION CHECK: FAIL (survived: $($survivors -join ', '))"; exit 1 }
Write-Host 'C1 MUTATION CHECK: PASS (all mutants killed)'
exit 0