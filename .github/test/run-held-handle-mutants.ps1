# 2.3.164 (C1, RC pass list item 3): mutation check for run-held-handle-upgrade.ps1.
# Builds mutant installers from installer\IPbind.iss with the C1 fix broken and
# requires the held-handle test to FAIL on each with "an exe is present after
# the failed update (C1)":
#   no-restore: DeinitializeSetup never copies the backup back.
#   no-backup:  the old exe is never copied aside at ssInstall.
# Throws if a mutation anchor is missing, so a refactor of the .iss cannot turn
# a mutant into a silent no-op. Run from the repo root.
param(
  [Parameter(Mandatory = $true)][string]$ExePath,
  [Parameter(Mandatory = $true)][string]$RealInstaller,
  [ValidateSet('prod', 'beta')][string]$Channel = 'prod',
  # Local runs only (MateBookX scratch); CI uses the default install path.
  [string]$InstallDir = ''
)
$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
. (Join-Path $PSScriptRoot 'TestScratch.ps1')
$iss = Join-Path $root 'installer\IPbind.iss'
$text = [IO.File]::ReadAllText($iss)
$mutants = [ordered]@{
  'no-restore' = @('if CopyFile(UpdBackup, UpdExe, False) then', 'if False then')
  'no-backup'  = @('UpdBackupMade := CopyFile(UpdExe, UpdBackup, False);', 'UpdBackupMade := False;')
}
$survivors = @()
foreach ($name in $mutants.Keys) {
  $find, $repl = $mutants[$name]
  $n = ([regex]::Matches($text, [regex]::Escape($find))).Count
  if ($n -ne 1) { throw "mutant ${name}: expected exactly one '$find' in IPbind.iss, found $n" }
  $mutantIss = Join-Path $root "installer\IPbind-mutant-c1-$name.iss"
  [IO.File]::WriteAllText($mutantIss, $text.Replace($find, $repl))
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
  $ta = @('-NoProfile', '-File', (Join-Path $PSScriptRoot 'run-held-handle-upgrade.ps1'), '-Installer', $mutantExe, '-Channel', $Channel, '-Cases', 'restore', '-Out', $testOut)
  if ($InstallDir) { $ta += @('-InstallDir', $InstallDir) }
  & powershell @ta
  $code = $LASTEXITCODE
  $report = Join-Path $testOut 'held-handle-upgrade.txt'
  $killed = ($code -ne 0) -and (Test-Path $report) -and (Select-String -Path $report -SimpleMatch 'FAIL: restore: an exe is present after the failed update (C1)' -Quiet)
  if ($killed) { Write-Host "MUTANT KILLED: c1-$name (held-handle test exit $code, C1 check failed)" }
  else { Write-Host "MUTANT SURVIVED: c1-$name (held-handle test exit $code)"; $survivors += $name }
}
if ($survivors.Count -gt 0) { Write-Host "C1 MUTATION CHECK: FAIL (survived: $($survivors -join ', '))"; exit 1 }
Write-Host 'C1 MUTATION CHECK: PASS (all mutants killed)'
exit 0
