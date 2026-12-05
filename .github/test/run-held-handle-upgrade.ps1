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
#   restore: the forced failure. Setup must exit non-zero and an exe with the
#            original bytes must be present afterwards, with a log line.
#   clean:   no fault. The upgrade must succeed and leave no backup file.
# Default install path unless -InstallDir is given (MateBookX local runs use a
# scratch folder; unsigned local builds never go to the default path there).
param(
  [Parameter(Mandatory = $true)][string]$Installer,
  [string]$InstallDir = '',
  [ValidateSet('prod', 'beta')][string]$Channel = 'prod',
  [string[]]$Cases = @('restore', 'clean'),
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
function Run-Setup([string]$name) {
  $setupLog = Join-Path $Work "$name.log"
  $argLine = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS=`"autoupdatecheck`" /DIR=`"$InstallDir`" /LOG=`"$setupLog`""
  L "setup ($name): $argLine"
  $p = Start-Process -FilePath $Installer -ArgumentList $argLine -PassThru
  $null = $p.Handle
  if (-not $p.WaitForExit(180000)) { L "setup ($name) still running after 180s"; Stop-Process -Id $p.Id -Force; throw "setup $name hung" }
  $p.WaitForExit()
  return @{ Code = $p.ExitCode; Log = $setupLog }
}
function Show-SetupLog([string]$path) {
  if (-not (Test-Path $path)) { L "  (no setup log at $path)"; return }
  Get-Content $path | Where-Object { $_ -match 'IPbind:|code 5|MoveFile|Rolling back|Abort|Installation process succeeded|Exit code' } | ForEach-Object { L "  setup log: $_" }
}
function Set-Fault {
  # Old exe: own protected ACL (inheritance off, explicit full control), so Inno can still delete it.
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
  L 'fault set: new files in the install folder cannot be renamed or deleted by this user; the old exe can'
}
function Clear-Fault {
  $da = (Get-Item -LiteralPath $InstallDir -Force).GetAccessControl('Access')
  foreach ($r in @($da.Access | Where-Object { $_.AccessControlType -eq 'Deny' -and -not $_.IsInherited })) { [void]$da.RemoveAccessRuleSpecific($r) }
  (Get-Item -LiteralPath $InstallDir -Force).SetAccessControl($da)
  Get-ChildItem -LiteralPath $InstallDir -Force -File | ForEach-Object {
    $a = (Get-Item -LiteralPath $_.FullName -Force).GetAccessControl('Access')
    foreach ($r in @($a.Access | Where-Object { $_.AccessControlType -eq 'Deny' -and -not $_.IsInherited })) { [void]$a.RemoveAccessRuleSpecific($r) }
    $a.SetAccessRuleProtection($false, $false)
    (Get-Item -LiteralPath $_.FullName -Force).SetAccessControl($a)
  }
  L 'fault cleared'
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
try {
  $r = Run-Setup 'install'
  if ($r.Code -ne 0 -or -not (Test-Path $Exe)) { throw "first install failed: exit $($r.Code), exe present=$(Test-Path $Exe)" }
  $orig = Sha $Exe
  L "installed; original exe sha=$orig"
  foreach ($case in $Cases) {
    L "=== case $case ==="
    if (-not (Test-Path $Exe)) { L 'exe missing before this case; re-installing'; $null = Run-Setup "reinstall-$case" }
    if ($case -eq 'restore') { Set-Fault }
    try { $r = Run-Setup "upgrade-$case" } finally { if ($case -eq 'restore') { Clear-Fault } }
    $present = Test-Path $Exe
    L "setup exit $($r.Code); exe present=$present"
    Show-SetupLog $r.Log
    if ($case -eq 'restore') {
      Check ((Test-Path $r.Log) -and (Select-String -Path $r.Log -Pattern 'code 5' -Quiet)) 'restore: the forced replace failure (code 5) happened'
      Check ($r.Code -ne 0) "restore: setup exits non-zero after the failed replace (got $($r.Code))"
      Check $present 'restore: an exe is present after the failed update (C1)'
      Check ($present -and (Sha $Exe) -eq $orig) 'restore: the exe has the original bytes'
      Check ((Test-Path $r.Log) -and (Select-String -Path $r.Log -Pattern 'IPbind: restored the previous' -Quiet)) 'restore: setup log says it restored the previous exe'
    } else {
      Check ($r.Code -eq 0) "clean: upgrade exits 0 (got $($r.Code))"
      Check $present 'clean: exe present'
      Check (-not (Test-Path $Backup)) 'clean: no backup file left after a successful upgrade'
      Check ((Test-Path $r.Log) -and (Select-String -Path $r.Log -Pattern 'IPbind: backed up' -Quiet)) 'clean: setup log shows the backup was made'
    }
  }
} finally {
  try { Clear-Fault } catch { L "clear fault: $($_.Exception.Message)" }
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
