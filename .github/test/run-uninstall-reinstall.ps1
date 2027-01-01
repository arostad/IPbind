# 2.3.169b: uninstalling with "remove data" checked must remove the install
# directory. The next interactive install must accept an empty folder or one
# containing only IPbind files, while still warning about an unrelated folder.
param(
  [Parameter(Mandatory=$true)][string]$NewInstaller,
  [Parameter(Mandatory=$true)][string]$Work,
  [string]$Log = ''
)
$ErrorActionPreference = 'Stop'
$NewInstaller = (Resolve-Path $NewInstaller).Path
New-Item -ItemType Directory -Force $Work | Out-Null

function Write-ReinstallLog([string]$s) {
  $line = "[$((Get-Date).ToString('HH:mm:ss.fff'))] $s"
  Write-Host $line
  if ($Log) { Add-Content -Path $Log -Value $line }
}

$beta = (Split-Path $NewInstaller -Leaf) -match '-beta\.exe$'
if ($beta) {
  $appName = 'IPbind Beta'
  $appId = '{3E0BECC0-9CDB-47D6-BFFB-5A6B0DEEFC27}_is1'
} else {
  $appName = 'IPbind'
  $appId = '{A42A329A-EDE5-4D63-B2C7-92947FE79E14}_is1'
}
$regPaths = @(
  "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$appId",
  "HKCU:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\$appId"
)
foreach ($k in $regPaths) {
  if (Test-Path -LiteralPath $k) { throw "$appName is already registered; refusing to run the reinstall test over it" }
}

$tool = Join-Path $Work 'UninstallReinstallTest.exe'
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
& (Join-Path $fw 'csc.exe') /nologo /target:exe /platform:x64 /r:System.dll /r:System.Core.dll /r:System.Drawing.dll "/r:$fw\WPF\UIAutomationClient.dll" "/r:$fw\WPF\UIAutomationTypes.dll" "/r:$fw\WPF\WindowsBase.dll" "/out:$tool" (Join-Path $PSScriptRoot 'UninstallReinstallTest.cs')
if ($LASTEXITCODE -ne 0) { throw 'could not compile UninstallReinstallTest.cs' }

$dir = Join-Path $Work 'reinstall'
$unrelated = Join-Path $Work 'unrelated'
$backup = Join-Path $Work 'data-backup'
$dataDirs = @(
  (Join-Path $env:APPDATA $appName),
  (Join-Path $env:LOCALAPPDATA $appName)
)
$oldPing = $env:IPBIND_SKIP_UPDATE_PING
$env:IPBIND_SKIP_UPDATE_PING = '1'
$failures = 0

function Invoke-Driver([string[]]$driverArgs) {
  $lines = @(& $tool @driverArgs 2>&1)
  $rc = $LASTEXITCODE
  foreach ($line in $lines) { Write-ReinstallLog ([string]$line) }
  return $rc
}
function Check-Result([bool]$ok, [string]$what) {
  if ($ok) { Write-ReinstallLog "PASS $what" }
  else { Write-ReinstallLog "FAIL $what"; $script:failures++ }
}

New-Item -ItemType Directory -Force $backup | Out-Null
try {
  for ($i=0; $i -lt $dataDirs.Count; $i++) {
    if (Test-Path -LiteralPath $dataDirs[$i]) {
      Copy-Item -LiteralPath $dataDirs[$i] -Destination (Join-Path $backup "d$i") -Recurse -Force
      Remove-Item -LiteralPath $dataDirs[$i] -Recurse -Force
    }
  }

  if (Test-Path -LiteralPath $dir) { throw "test directory already exists: $dir" }
  $p = Start-Process -FilePath $NewInstaller -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/DIR="' + $dir + '"')) -Wait -PassThru
  if ($p.ExitCode -ne 0) { throw "silent install failed: $($p.ExitCode)" }

  $rc = Invoke-Driver @('uninstall',$appName,(Join-Path $dir 'unins000.exe'),(Join-Path $Work 'uninstall-remove-data.png'))
  Check-Result ($rc -eq 0) "interactive uninstall with remove data checked completed"
  Start-Sleep -Milliseconds 500
  $remaining = @()
  if (Test-Path -LiteralPath $dir) {
    $remaining = @(Get-ChildItem -LiteralPath $dir -Force -Recurse | ForEach-Object { $_.FullName.Substring($dir.Length).TrimStart('\') })
    Write-ReinstallLog ("install directory remains; files: " + $(if ($remaining.Count) { $remaining -join ', ' } else { '(empty)' }))
  }
  Check-Result (-not (Test-Path -LiteralPath $dir)) "install directory is gone after uninstall with remove data"

  # Older uninstallers (including 2.3.142b) leave an empty directory.
  New-Item -ItemType Directory -Force $dir | Out-Null
  $rc = Invoke-Driver @('probe',$appName,$NewInstaller,$dir,(Join-Path $Work 'empty-folder-warning.png'))
  Check-Result ($rc -eq 0) "installer does not show Folder Exists for an empty leftover folder"

  # gilfoyle M1: a backup file alone is not evidence of an IPbind install, so the warning shows.
  $exeName = if ($beta) { 'IPbind Beta.exe' } else { 'IPbind.exe' }
  Set-Content -LiteralPath (Join-Path $dir ($exeName + '.update-backup')) -Value 'test backup' -Encoding ASCII
  $rc = Invoke-Driver @('probe',$appName,$NewInstaller,$dir,(Join-Path $Work 'owned-folder-warning.png'))
  Check-Result ($rc -eq 10) "installer warns for a leftover folder holding only a backup file, with no real IPbind exe"
  Remove-Item -LiteralPath $dir -Recurse -Force

  New-Item -ItemType Directory -Force $unrelated | Out-Null
  Set-Content -LiteralPath (Join-Path $unrelated 'my-documents.txt') -Value 'unrelated' -Encoding ASCII
  $rc = Invoke-Driver @('probe',$appName,$NewInstaller,$unrelated,(Join-Path $Work 'unrelated-folder-warning.png'))
  Check-Result ($rc -eq 10) "installer still warns before installing into an unrelated folder"
  Check-Result (Test-Path -LiteralPath (Join-Path $unrelated 'my-documents.txt')) "unrelated file is preserved"
  # gilfoyle M1: generic file names alone are not evidence of an IPbind install.
  foreach ($generic in 'LICENSE.txt', 'update-error.txt') {
    $g = Join-Path $Work ('generic-' + $generic)
    New-Item -ItemType Directory -Force $g | Out-Null
    Set-Content -LiteralPath (Join-Path $g $generic) -Value 'user file, not IPbind' -Encoding ASCII
    $rc = Invoke-Driver @('probe',$appName,$NewInstaller,$g,(Join-Path $Work ('generic-' + $generic + '.png')))
    Check-Result ($rc -eq 10) "installer warns before installing into a folder that holds only a user $generic"
    Check-Result ((Get-Content -LiteralPath (Join-Path $g $generic) -Raw) -match 'user file, not IPbind') "user $generic is preserved"
  }
  # A file named like the app exe but without IPbind's version resource is not evidence either.
  $fake = Join-Path $Work 'fake-exe'
  New-Item -ItemType Directory -Force $fake | Out-Null
  Set-Content -LiteralPath (Join-Path $fake $exeName) -Value 'not an IPbind exe' -Encoding ASCII
  $rc = Invoke-Driver @('probe',$appName,$NewInstaller,$fake,(Join-Path $Work 'fake-exe-warning.png'))
  Check-Result ($rc -eq 10) "installer warns when $exeName in the folder is not IPbind"
  # A leftover real IPbind exe is evidence of a previous install.
  $real = Join-Path $Work 'real-leftover'
  New-Item -ItemType Directory -Force $real | Out-Null
  $builtExe = Join-Path (Split-Path $PSScriptRoot -Parent | Split-Path -Parent) 'IPbind.exe'
  if (-not (Test-Path -LiteralPath $builtExe)) { $builtExe = Join-Path $PWD 'IPbind.exe' }
  Copy-Item -LiteralPath $builtExe -Destination (Join-Path $real $exeName)
  Set-Content -LiteralPath (Join-Path $real 'LICENSE.txt') -Value 'license' -Encoding ASCII
  $rc = Invoke-Driver @('probe',$appName,$NewInstaller,$real,(Join-Path $Work 'real-leftover.png'))
  Check-Result ($rc -eq 0) "installer does not warn for a leftover folder holding the real $exeName"

  # gilfoyle M2: uninstalling from a folder that also holds user files and a user subfolder
  # must keep them, with and without removing data.
  foreach ($mode in 'keep-data', 'remove-data') {
    $mix = Join-Path $Work ('mixed-' + $mode)
    $p = Start-Process -FilePath $NewInstaller -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',('/DIR="' + $mix + '"')) -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "silent install failed for ${mix}: $($p.ExitCode)" }
    Set-Content -LiteralPath (Join-Path $mix 'my-notes.txt') -Value "user notes $mode" -Encoding ASCII
    New-Item -ItemType Directory -Force (Join-Path $mix 'my-folder') | Out-Null
    Set-Content -LiteralPath (Join-Path $mix 'my-folder\inside.txt') -Value "user subfolder $mode" -Encoding ASCII
    $un = Join-Path $mix 'unins000.exe'
    $uargs = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART')
    if ($mode -eq 'remove-data') { $uargs += '/REMOVEDATA=1' }
    Start-Process -FilePath $un -ArgumentList $uargs -Wait
    Start-Sleep -Seconds 3
    $notes = Join-Path $mix 'my-notes.txt'
    $inside = Join-Path $mix 'my-folder\inside.txt'
    Check-Result ((Test-Path -LiteralPath $notes) -and ((Get-Content -LiteralPath $notes -Raw).Trim() -eq "user notes $mode")) "uninstall ($mode) keeps a user file in the install folder"
    Check-Result ((Test-Path -LiteralPath $inside) -and ((Get-Content -LiteralPath $inside -Raw).Trim() -eq "user subfolder $mode")) "uninstall ($mode) keeps a user subfolder and its file in the install folder"
    Check-Result (-not (Test-Path -LiteralPath (Join-Path $mix $exeName))) "uninstall ($mode) removes $exeName"
  }
}
finally {
  $u = Join-Path $dir 'unins000.exe'
  if (Test-Path -LiteralPath $u) {
    Start-Process -FilePath $u -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait
  }
  for ($i=0; $i -lt $dataDirs.Count; $i++) {
    $saved = Join-Path $backup "d$i"
    if (Test-Path -LiteralPath $dataDirs[$i]) { Remove-Item -LiteralPath $dataDirs[$i] -Recurse -Force }
    if (Test-Path -LiteralPath $saved) { Copy-Item -LiteralPath $saved -Destination $dataDirs[$i] -Recurse -Force }
  }
  $env:IPBIND_SKIP_UPDATE_PING = $oldPing
}
Write-ReinstallLog "UNINSTALL_REINSTALL_FAILS=$failures"
if ($failures -gt 0) { exit 1 }
exit 0
