# 2.3.164 (C1, gilfoyle Critical; RC pass list item 3): a failed update must
# never leave the machine without the app. On MateBookX (Dec 5 2026) the
# 162b->163b update failed: Inno deleted the old exe, the MoveFile of the new
# copy failed with code 5 (Access is denied; Bitdefender was holding and
# deleting the new file), rollback ran, and no exe was left.
#
# Windows 10+ deletes with POSIX semantics, so a handle on the OLD exe no
# longer blocks the replace. What fails is the rename of Inno's NEW temp copy.
# This test forces exactly that, deterministically: the old exe keeps its own
# (protected) ACL so Inno can delete it, while the install folder denies this
# user DELETE on new files and Delete-child on the folder, so the MoveFile of
# the temp copy fails with code 5.
#   restore: the forced failure. Setup must exit non-zero and the marked
#            pre-upgrade exe (M2) must be present afterwards, with a log line.
#   clean:   no fault. The upgrade must succeed, write the shipped exe (not
#            the marked one), and leave no backup file.
#   stale-clean: a leftover .update-backup with different bytes must not replace
#            the exe on a successful upgrade, and the stale file must be removed.
#   stale-abort: the same leftover must not replace the exe if Setup is aborted
#            before a backup is made.
#   backup-fail (M1): if the existing exe cannot be backed up, Setup must abort
#            before replacing anything, and the marked exe must still be there.
# 2.3.165 (RC item 3): restore and backup-fail must also give the user the
# update-failed notice. Every setup run here passes /IPBINDTESTNOTICELOG, so the
# installer logs the notice text instead of showing its MsgBox (which would block
# an unattended run); the checks look for that log line, and clean must not have it.
#   app-shows (R3): the same forced failure, run the way a 2.3.165+ helper runs
#            Setup (/IPBINDAPPSHOWSUPDATEERROR, because that app shows
#            update-error.txt itself). The old exe must still come back, the
#            installer must not show its notice, and it must log that it skipped it.
#   restore-fail (R1): the forced failure plus an exclusive lock on the backup
#            (taken as soon as Setup has finished writing it), so the restore
#            cannot copy it back. Setup must log that it could not restore and
#            give the restore-failed notice with the backup path, and the backup
#            must still hold the marked bytes. The exe is gone afterwards, so the
#            next case re-installs first.
# Default install path unless -InstallDir is given (MateBookX local runs use a
# scratch folder; unsigned local builds never go to the default path there).
# The install-folder ACL is always put back in a finally block; if that restore
# fails, this test FAILs so no runner is left with a broken folder.
param(
  [Parameter(Mandatory = $true)][string]$Installer,
  [string]$InstallDir = '',
  [ValidateSet('prod', 'beta')][string]$Channel = 'prod',
  [string[]]$Cases = @('restore', 'app-shows', 'clean', 'stale-clean', 'stale-abort', 'backup-fail', 'restore-fail'),
  [string]$Out = ''
)
$ErrorActionPreference = 'Stop'
$env:IPBIND_SKIP_UPDATE_PING = '1'
. (Join-Path $PSScriptRoot 'TestScratch.ps1')
$Work = New-IPbindScratchDir -Name 'held-handle-upgrade'
if ($Channel -eq 'beta') {
  $AppTitle = 'IPbind Beta'; $ExeName = 'IPbind Beta.exe'; $Guid = '3E0BECC0-9CDB-47D6-BFFB-5A6B0DEEFC27'
} else {
  $AppTitle = 'IPbind'; $ExeName = 'IPbind.exe'; $Guid = 'A42A329A-EDE5-4D63-B2C7-92947FE79E14'
}
if (-not $InstallDir) { $InstallDir = Join-Path $env:LOCALAPPDATA "Programs\$AppTitle" }
$InstallDir = [IO.Path]::GetFullPath($InstallDir)
$Key = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{$Guid}_is1"
$Exe = Join-Path $InstallDir $ExeName
$Backup = $Exe + '.update-backup'
$Installer = (Resolve-Path $Installer).Path
$log = $null
if ($Out) { New-Item -ItemType Directory -Force $Out | Out-Null; $log = Join-Path $Out 'held-handle-upgrade.txt' }
$script:failures = @()
$script:faultSet = $false
$me = [Security.Principal.WindowsIdentity]::GetCurrent().User

function L([string]$s) {
  $line = "[$((Get-Date).ToString('HH:mm:ss.fff'))] $s"
  Write-Host $line
  if ($log) { Add-Content -Path $log -Value $line }
}
function Check([bool]$ok, [string]$what) {
  if ($ok) { L "PASS: $what" } else { L "FAIL: $what"; $script:failures += $what }
}
function Sha([string]$p) { (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash }
function Run-Setup([string]$name, [string]$extra = '') {
  $setupLog = Join-Path $Work "$name.log"
  $argLine = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /IPBINDTESTNOTICELOG /TASKS=`"autoupdatecheck`" /DIR=`"$InstallDir`" /LOG=`"$setupLog`" $extra"
  L "setup ($name): $argLine"
  $p = Start-Process -FilePath $Installer -ArgumentList $argLine.Trim() -PassThru
  $null = $p.Handle
  if (-not $p.WaitForExit(180000)) { L "setup ($name) still running after 180s"; Stop-Process -Id $p.Id -Force; throw "setup $name hung" }
  $p.WaitForExit()
  return @{ Code = $p.ExitCode; Log = $setupLog }
}
$Apos = [char]0x2019
$NoticeText = "IPbind couldn${Apos}t install the update, so your current version was kept. Another program, often antivirus, may have blocked the file. Details: "
# Inno writes its log as UTF-8; read it that way so the curly apostrophe matches.
function Get-LogLine([string]$path, [string]$prefix) {
  if (-not (Test-Path $path)) { return $null }
  return (Get-Content -LiteralPath $path -Encoding UTF8 | Where-Object { $_.Contains($prefix) } | Select-Object -First 1)
}
# The notice line must carry the exact user text, including the log path.
function Test-Notice([string]$path) {
  $line = Get-LogLine $path 'IPbind: update-failed notice (test switch, not shown): '
  if (-not $line) { return $false }
  $ok = $line.EndsWith("$NoticeText$path.")
  if (-not $ok) { L "  notice line: $line" }
  return $ok
}
# R3: with /IPBINDAPPSHOWSUPDATEERROR the installer logs the same text as skipped.
function Test-NoticeSkipped([string]$path) {
  $line = Get-LogLine $path 'IPbind: update-failed notice skipped (the app shows update-error.txt): '
  if (-not $line) { return $false }
  $ok = $line.EndsWith("$NoticeText$path.")
  if (-not $ok) { L "  skip line: $line" }
  return $ok
}
# R1: the restore-failed notice names the saved copy.
function Test-RestoreFailedNotice([string]$path) {
  $line = Get-LogLine $path 'IPbind: restore-failed notice (test switch, not shown): '
  if (-not $line) { return $false }
  $want = "IPbind couldn${Apos}t install the update and couldn${Apos}t put the previous version back. A copy is saved at $Backup. Reinstall IPbind from ipbind.com."
  $ok = $line.EndsWith($want)
  if (-not $ok) { L "  restore-failed line: $line" }
  return $ok
}
# R1: start Setup, and as soon as it has finished writing the backup (same size
# as the exe and no longer open by Setup), hold it exclusively until Setup exits
# so the restore copy cannot read it.
function Run-SetupLockingBackup([string]$name, [long]$exeSize) {
  $setupLog = Join-Path $Work "$name.log"
  $argLine = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /IPBINDTESTNOTICELOG /TASKS=`"autoupdatecheck`" /DIR=`"$InstallDir`" /LOG=`"$setupLog`""
  L "setup ($name, locking the backup once written): $argLine"
  $p = Start-Process -FilePath $Installer -ArgumentList $argLine -PassThru
  $null = $p.Handle
  $lock = $null
  $sw = [Diagnostics.Stopwatch]::StartNew()
  try {
    while (-not $p.HasExited) {
      if ($sw.Elapsed.TotalSeconds -gt 180) { L "setup ($name) still running after 180s"; Stop-Process -Id $p.Id -Force; throw "setup $name hung" }
      if (-not $lock -and (Test-Path -LiteralPath $Backup) -and (Get-Item -LiteralPath $Backup -Force).Length -eq $exeSize) {
        try { $lock = [IO.File]::Open($Backup, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None); L "holding exclusive lock on $Backup after Setup wrote it" } catch { $lock = $null }
      }
      Start-Sleep -Milliseconds 50
    }
    $p.WaitForExit()
  } finally {
    if ($lock) { $lock.Dispose(); L 'released the backup lock' }
  }
  return @{ Code = $p.ExitCode; Log = $setupLog; Locked = [bool]$lock }
}
function Show-SetupLog([string]$path) {
  if (-not (Test-Path $path)) { L "  (no setup log at $path)"; return }
  Get-Content $path | Where-Object { $_ -match 'IPbind:|code 5|MoveFile|Rolling back|Abort|Installation process succeeded|Exit code|test abort' } | ForEach-Object { L "  setup log: $_" }
}
function Set-Fault {
  $fa = (Get-Item -LiteralPath $Exe -Force).GetAccessControl('Access')
  $fa.SetAccessRuleProtection($true, $true)
  (Get-Item -LiteralPath $Exe -Force).SetAccessControl($fa)
  $fa = (Get-Item -LiteralPath $Exe -Force).GetAccessControl('Access')
  $fa.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($me, 'FullControl', 'Allow')))
  (Get-Item -LiteralPath $Exe -Force).SetAccessControl($fa)
  $da = (Get-Item -LiteralPath $InstallDir -Force).GetAccessControl('Access')
  $da.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($me, 'DeleteSubdirectoriesAndFiles', 'None', 'None', 'Deny')))
  $da.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($me, 'Delete', 'ObjectInherit', 'InheritOnly', 'Deny')))
  (Get-Item -LiteralPath $InstallDir -Force).SetAccessControl($da)
  $script:faultSet = $true
  L 'fault set: new files in the install folder cannot be renamed or deleted by this user; the old exe can'
}
function Clear-Fault {
  if (-not (Test-Path -LiteralPath $InstallDir)) {
    $script:faultSet = $false
    L 'fault cleared (install dir gone)'
    return $true
  }
  try {
    $da = (Get-Item -LiteralPath $InstallDir -Force).GetAccessControl('Access')
    foreach ($r in @($da.Access | Where-Object { $_.AccessControlType -eq 'Deny' -and -not $_.IsInherited })) { [void]$da.RemoveAccessRuleSpecific($r) }
    (Get-Item -LiteralPath $InstallDir -Force).SetAccessControl($da)
    Get-ChildItem -LiteralPath $InstallDir -Force -File -ErrorAction SilentlyContinue | ForEach-Object {
      $a = (Get-Item -LiteralPath $_.FullName -Force).GetAccessControl('Access')
      foreach ($r in @($a.Access | Where-Object { $_.AccessControlType -eq 'Deny' -and -not $_.IsInherited })) { [void]$a.RemoveAccessRuleSpecific($r) }
      $a.SetAccessRuleProtection($false, $false)
      (Get-Item -LiteralPath $_.FullName -Force).SetAccessControl($a)
    }
    $left = @(((Get-Item -LiteralPath $InstallDir -Force).GetAccessControl('Access')).Access | Where-Object { $_.AccessControlType -eq 'Deny' -and -not $_.IsInherited })
    if ($left.Count -gt 0) { throw "deny ACE(s) still on the install folder" }
    $script:faultSet = $false
    L 'fault cleared'
    return $true
  } catch {
    L "ACL restore failed: $($_.Exception.Message)"
    return $false
  }
}
function Restore-AclFinally([string]$why) {
  if (-not $script:faultSet) { return }
  if (-not (Clear-Fault)) { Check $false $why }
}
function Add-ExeMarker {
  $before = Sha $Exe
  $bytes = [Text.Encoding]::ASCII.GetBytes("`r`nIPBIND-C1-MARKER")
  $ok = $false
  foreach ($i in 1..10) {
    try {
      $fs = [IO.File]::Open($Exe, [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::None)
      try { $fs.Write($bytes, 0, $bytes.Length) } finally { $fs.Dispose() }
      $ok = $true
      break
    } catch {
      L "marker append attempt ${i}: $($_.Exception.Message)"
      Start-Sleep -Milliseconds 300
    }
  }
  if (-not $ok) { throw "could not append the marker to $Exe" }
  $sha = Sha $Exe
  if ($sha -eq $before) { throw 'appending the marker did not change the exe hash' }
  L "marked installed exe sha=$sha"
  return $sha
}
function New-StaleBackup {
  Set-Content -LiteralPath $Backup -Value ('STALE-BACKUP-' + [guid]::NewGuid().ToString('N')) -NoNewline
  $sha = Sha $Backup
  L "planted stale backup sha=$sha"
  return $sha
}
function Uninstall-Silent {
  $unins = Join-Path $InstallDir 'unins000.exe'
  if (Test-Path $unins) {
    $u = Start-Process -FilePath $unins -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
    L "silent uninstall exit $($u.ExitCode)"
  }
}

if (Test-Path $Key) { throw "$AppTitle is already registered at $Key; refusing to touch an existing install" }
if (Test-Path $Exe) { throw "$Exe already exists; refusing to touch an existing install" }
L "installer $Installer sha=$(Sha $Installer)"
L "install dir $InstallDir"
$backupLock = $null
try {
  $r = Run-Setup 'install'
  if ($r.Code -ne 0 -or -not (Test-Path $Exe)) { throw "first install failed: exit $($r.Code), exe present=$(Test-Path $Exe)" }
  $shipped = Sha $Exe
  L "installed; shipped exe sha=$shipped"
  $marked = Add-ExeMarker
  foreach ($case in $Cases) {
    L "=== case $case ==="
    if (-not (Test-Path $Exe)) { L 'exe missing before this case; re-installing'; $null = Run-Setup "reinstall-$case"; $marked = Add-ExeMarker }
    $staleSha = $null
    if ($case -eq 'restore-fail' -and (Test-Path -LiteralPath $Backup)) { Remove-Item -LiteralPath $Backup -Force; L 'removed a leftover backup before restore-fail' }
    if ($case -eq 'restore' -or $case -eq 'app-shows' -or $case -eq 'restore-fail') { Set-Fault }
    if ($case -eq 'stale-clean' -or $case -eq 'stale-abort') { $staleSha = New-StaleBackup }
    if ($case -eq 'stale-abort' -or $case -eq 'backup-fail') {
      if ((Sha $Exe) -eq $shipped) { $marked = Add-ExeMarker }
    }
    if ($case -eq 'backup-fail') {
      $backupLock = [IO.File]::Open($Backup, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
      L "holding exclusive lock on $Backup so the backup copy fails"
    }
    try {
      if ($case -eq 'stale-abort') { $r = Run-Setup "upgrade-$case" '/IPBINDTESTABORTBEFOREINSTALL' }
      elseif ($case -eq 'app-shows') { $r = Run-Setup "upgrade-$case" '/IPBINDAPPSHOWSUPDATEERROR' }
      elseif ($case -eq 'restore-fail') { $r = Run-SetupLockingBackup "upgrade-$case" (Get-Item -LiteralPath $Exe -Force).Length }
      else { $r = Run-Setup "upgrade-$case" }
    } finally {
      if ($backupLock) { $backupLock.Dispose(); $backupLock = $null; L 'released the backup lock' }
      Restore-AclFinally 'ACL restore: the install-folder ACL was put back after the held upgrade'
    }
    $present = Test-Path $Exe
    L "setup exit $($r.Code); exe present=$present"
    Show-SetupLog $r.Log
    if ($case -eq 'restore') {
      Check ((Test-Path $r.Log) -and (Select-String -Path $r.Log -Pattern 'code 5' -Quiet)) 'restore: the forced replace failure (code 5) happened'
      Check ($r.Code -ne 0) "restore: setup exits non-zero after the failed replace (got $($r.Code))"
      Check $present 'restore: an exe is present after the failed update (C1)'
      Check ($present -and (Sha $Exe) -eq $marked) 'restore: the exe has the marked pre-upgrade bytes (M2)'
      Check ($present -and (Sha $Exe) -ne $shipped) 'restore: the exe is not the shipped (unmarked) bytes'
      Check ((Test-Path $r.Log) -and (Select-String -Path $r.Log -Pattern 'IPbind: restored the previous' -Quiet)) 'restore: setup log says it restored the previous exe'
      Check (Test-Notice $r.Log) 'restore: setup log has the update-failed notice (RC item 3)'
      Check (-not (Get-LogLine $r.Log 'notice skipped')) 'restore: no skip line without /IPBINDAPPSHOWSUPDATEERROR (old helpers still get the notice)'
    } elseif ($case -eq 'app-shows') {
      Check ((Test-Path $r.Log) -and (Select-String -Path $r.Log -Pattern 'code 5' -Quiet)) 'app-shows: the forced replace failure (code 5) happened'
      Check ($r.Code -ne 0) "app-shows: setup exits non-zero after the failed replace (got $($r.Code))"
      Check ($present -and (Sha $Exe) -eq $marked) 'app-shows: the exe has the marked pre-upgrade bytes'
      Check (-not (Get-LogLine $r.Log 'IPbind: update-failed notice (test switch, not shown): ')) 'app-shows: the installer does not give its notice when the app will show it (R3)'
      Check (-not (Get-LogLine $r.Log 'IPbind: showing the update-failed notice')) 'app-shows: no notice MsgBox (R3)'
      Check (Test-NoticeSkipped $r.Log) 'app-shows: setup log says the notice was skipped, with its text (R3)'
    } elseif ($case -eq 'restore-fail') {
      Check $r.Locked 'restore-fail: the backup was locked after Setup wrote it'
      Check ((Test-Path $r.Log) -and (Select-String -Path $r.Log -Pattern 'code 5' -Quiet)) 'restore-fail: the forced replace failure (code 5) happened'
      Check ($r.Code -ne 0) "restore-fail: setup exits non-zero (got $($r.Code))"
      Check ((Test-Path $r.Log) -and (Select-String -Path $r.Log -Pattern 'IPbind: could not restore the previous exe' -Quiet)) 'restore-fail: setup log says it could not restore'
      Check ((Test-Path -LiteralPath $Backup) -and (Sha $Backup) -eq $marked) 'restore-fail: the backup still holds the marked bytes'
      Check (Test-RestoreFailedNotice $r.Log) 'restore-fail: setup log has the restore-failed notice with the backup path (R1)'
      Check (-not (Get-LogLine $r.Log 'IPbind: update-failed notice (test switch')) 'restore-fail: no "current version was kept" notice when it was not kept'
    } elseif ($case -eq 'clean') {
      Check ($r.Code -eq 0) "clean: upgrade exits 0 (got $($r.Code))"
      Check $present 'clean: exe present'
      Check ($present -and (Sha $Exe) -eq $shipped) 'clean: the exe is the shipped bytes (marker replaced)'
      Check (-not (Test-Path $Backup)) 'clean: no backup file left after a successful upgrade'
      Check ((Test-Path $r.Log) -and (Select-String -Path $r.Log -Pattern 'IPbind: backed up' -Quiet)) 'clean: setup log shows the backup was made'
      Check ((Test-Path $r.Log) -and -not (Select-String -Path $r.Log -SimpleMatch 'IPbind: update-failed notice' -Quiet)) 'clean: no update-failed notice after a successful upgrade'
    } elseif ($case -eq 'stale-clean') {
      Check ($r.Code -eq 0) "stale-clean: upgrade exits 0 (got $($r.Code))"
      Check $present 'stale-clean: exe present'
      Check ($present -and (Sha $Exe) -ne $staleSha) 'stale-clean: the exe was not replaced by the stale backup'
      Check ($present -and (Sha $Exe) -eq $shipped) 'stale-clean: the exe is the shipped bytes'
      Check (-not (Test-Path $Backup)) 'stale-clean: the stale backup was removed'
    } elseif ($case -eq 'stale-abort') {
      Check ($r.Code -ne 0) "stale-abort: setup exits non-zero after the abort before ssInstall (got $($r.Code))"
      Check $present 'stale-abort: exe present'
      Check ($present -and (Sha $Exe) -ne $staleSha) 'stale-abort: the exe was not replaced by the stale backup'
      Check ($present -and (Sha $Exe) -eq $marked) 'stale-abort: the marked exe is still in place'
    } elseif ($case -eq 'backup-fail') {
      Check ((Test-Path $r.Log) -and (Select-String -Path $r.Log -Pattern 'could not back up' -Quiet)) 'backup-fail: setup log says it could not back up the exe'
      Check ($r.Code -ne 0) "backup-fail: setup exits non-zero (got $($r.Code))"
      Check $present 'backup-fail: exe present'
      Check ($present -and (Sha $Exe) -eq $marked) 'backup-fail: the marked exe is still in place (M1, no replace)'
      Check ((Test-Path $r.Log) -and -not (Select-String -Path $r.Log -Pattern 'Installation process succeeded' -Quiet)) 'backup-fail: the install did not succeed'
      Check (Test-Notice $r.Log) 'backup-fail: setup log has the update-failed notice (RC item 3)'
    } else { throw "unknown case $case" }
  }
} finally {
  if ($backupLock) { try { $backupLock.Dispose() } catch {}; $backupLock = $null }
  Restore-AclFinally 'ACL restore: the install-folder ACL was put back'
  Uninstall-Silent
  Check (-not (Test-Path $Key)) 'cleanup: uninstall key removed'
  if (Test-Path $InstallDir) {
    L "leftover in install dir: $((Get-ChildItem $InstallDir -Force | ForEach-Object Name) -join ', ')"
    Remove-Item -Recurse -Force $InstallDir -ErrorAction SilentlyContinue
  }
}
if ($script:failures.Count -gt 0) { L "HELD-HANDLE UPGRADE: FAIL ($($script:failures.Count))"; exit 1 }
L 'HELD-HANDLE UPGRADE: PASS'
exit 0