# 2.3.163 (R1, R8, R9, R10): REAL silent installer/uninstaller runs against the
# Beta installer. Backs up the real install, settings, shortcuts and uninstall
# key first and ALWAYS restores them. Run: powershell -NoProfile -File <this> -Installer <exe> -Out <dir>
param([Parameter(Mandatory=$true)][string]$Installer, [Parameter(Mandatory=$true)][string]$Out, [string]$Tag='ic')
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force $Out | Out-Null
$log = Join-Path $Out "installer-choices-$Tag.txt"
Set-Content $log ''
function L([string]$s) { $line = "[$((Get-Date).ToString('HH:mm:ss'))] $s"; Add-Content $log $line; Write-Host $line }
function C([string]$name, [bool]$ok, [string]$detail = '') { if ($ok) { L "PASS $name" } else { L "FAIL $name $detail" } }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
$env:IPBIND_SKIP_UPDATE_PING = $null
$app = Join-Path $env:LOCALAPPDATA 'Programs\IPbind Beta'
$data = Join-Path $env:APPDATA 'IPbind Beta'
$desk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'IPbind Beta.lnk'
$menu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\IPbind Beta.lnk'
$unRoot = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall'
$bak = Join-Path $Out "backup-$Tag"
# robocopy /MIR (never Copy-Item -Recurse onto an existing folder, which nests it).
function Mirror([string]$from, [string]$to) {
  & robocopy.exe $from $to /MIR /COPY:DAT /DCOPY:DAT /R:5 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
  if ($LASTEXITCODE -ge 8) { L "FAIL mirror $from -> $to (robocopy $LASTEXITCODE)" }
}
function Snap([string]$dir) { if (-not (Test-Path $dir)) { return '(none)' }; (Get-ChildItem $dir -Recurse -File -Force | Sort-Object FullName | ForEach-Object { $_.FullName.Substring($dir.Length) + ' ' + (Get-FileHash $_.FullName).Hash }) -join "`n" }
function StopApp { Get-Process -ea SilentlyContinue | Where-Object { $_.ProcessName -like '_iu*' -or $_.ProcessName -like 'unins*' -or $_.ProcessName -like '_unins*' -or $_.ProcessName -eq 'IPbind Beta' -or $_.ProcessName -like 'IPbind-Installer*' } | Stop-Process -Force -ea SilentlyContinue; Start-Sleep -Milliseconds 700 }
function UnKey { Get-ChildItem $unRoot -ea SilentlyContinue | Where-Object { $_.PSChildName -like '*_is1' -and [string](Get-ItemProperty $_.PSPath -ea SilentlyContinue).DisplayName -like 'IPbind Beta*' } }
function Backup {
  StopApp
  Remove-Item -Recurse -Force $bak -ea SilentlyContinue
  New-Item -ItemType Directory -Force $bak | Out-Null
  $m = @{ app = (Test-Path $app); data = (Test-Path $data); desk = (Test-Path $desk); menu = (Test-Path $menu); key = (@(UnKey).Count -gt 0) }
  if ($m.app) { Mirror $app (Join-Path $bak 'app') }
  if ($m.data) { Mirror $data (Join-Path $bak 'data') }
  if ($m.desk) { Copy-Item -Force $desk (Join-Path $bak 'desk.lnk') }
  if ($m.menu) { Copy-Item -Force $menu (Join-Path $bak 'menu.lnk') }
  if ($m.key) { $k = (UnKey | Select-Object -First 1).Name -replace '^HKEY_CURRENT_USER','HKCU'; & reg.exe export $k (Join-Path $bak 'key.reg') /y | Out-Null; Set-Content (Join-Path $bak 'keyname.txt') $k }
  $m | ConvertTo-Json | Set-Content (Join-Path $bak 'manifest.json')
  L "backup of the real state: $(($m.GetEnumerator() | ForEach-Object { $_.Key + '=' + $_.Value }) -join ' ')"
  return $m
}
function Reset { StopApp; foreach ($k in @(UnKey)) { Remove-Item -Recurse -Force $k.PSPath -ea SilentlyContinue }; Remove-Item -Recurse -Force $app, $data -ea SilentlyContinue; Remove-Item -Force $desk, $menu -ea SilentlyContinue }
function Restore($m) {
  Reset
  if ($m.app) { Mirror (Join-Path $bak 'app') $app }
  if ($m.data) { Mirror (Join-Path $bak 'data') $data }
  if ($m.desk) { Copy-Item -Force (Join-Path $bak 'desk.lnk') $desk }
  if ($m.menu) { Copy-Item -Force (Join-Path $bak 'menu.lnk') $menu }
  if ($m.key) { & reg.exe import (Join-Path $bak 'key.reg') 2>&1 | Out-Null }
  if ($m.app -and (Snap $app) -ne (Snap (Join-Path $bak 'app'))) { L 'FAIL restore: install folder differs from the backup' }
  if ($m.data -and (Snap $data) -ne (Snap (Join-Path $bak 'data'))) { L 'FAIL restore: settings folder differs from the backup' }
  L "restored the real state (app=$($m.app) data=$($m.data) desk=$($m.desk) menu=$($m.menu) key=$($m.key); now app=$(Test-Path $app) data=$(Test-Path $data) desk=$(Test-Path $desk) menu=$(Test-Path $menu) key=$(@(UnKey).Count -gt 0))"
}
$script:instN = 0
function Inst([string[]]$more = @()) { $script:instN++; $p = Start-Process $Installer -ArgumentList (@('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/LOG=`"$Out\inno-$Tag-$($script:instN).log`"") + $more) -Wait -PassThru; StopApp; if ($p.ExitCode -ne 0) { L "installer exit code $($p.ExitCode) (log inno-$Tag-$($script:instN).log)" }; return $p.ExitCode }
function Uninst([string[]]$more = @()) { $p = Start-Process (Join-Path $app 'unins000.exe') -ArgumentList (@('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART') + $more) -Wait -PassThru; Start-Sleep -Seconds 3; return $p.ExitCode }
function Mode { $f = Join-Path $data 'update-check.txt'; if (Test-Path $f) { (Get-Content -Raw $f).Trim() } else { '(missing)' } }
function Texts($win) { ($win.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join ' | ' }
function PromptTexts {
  Start-Process (Join-Path $app 'unins000.exe')
  $end = (Get-Date).AddSeconds(25); $dlg = $null
  while ((Get-Date) -lt $end -and -not $dlg) { foreach ($w in $AE::RootElement.FindAll($TS::Children, [System.Windows.Automation.Condition]::TrueCondition)) { if ($w.Current.Name -eq 'Uninstall IPbind Beta') { $dlg = $w; break } }; Start-Sleep -Milliseconds 300 }
  if (-not $dlg) { StopApp; return '(no prompt)' }
  Start-Sleep 1; $t = Texts $dlg; StopApp; return $t
}
$m = Backup
try {
  Reset
  # R1: the About choice survives a silent update
  C 'R1 fresh silent install exits 0' ((Inst) -eq 0)
  C 'R1 fresh install: update-check.txt = auto' ((Mode) -eq 'auto') "got '$(Mode)'"
  Set-Content $data\update-check.txt 'manual'
  C 'R1 silent re-install exits 0' ((Inst) -eq 0)
  C 'R1 About "manual" survives a silent update' ((Mode) -eq 'manual') "got '$(Mode)'"
  Set-Content $data\update-check.txt 'auto'
  C 'R1 silent re-install with /MERGETASKS=!autoupdatecheck exits 0' ((Inst @('/MERGETASKS=!autoupdatecheck')) -eq 0)
  C 'R1 silent keeps the existing file (auto stays auto)' ((Mode) -eq 'auto') "got '$(Mode)'"
  # R10: the desktop shortcut is a choice and stays off after an update
  Reset
  C 'R10 fresh silent install: desktop shortcut created by default' ((Inst) -eq 0 -and (Test-Path $desk)) "desk=$desk"
  Reset
  C 'R10 /MERGETASKS=!desktopicon exits 0' ((Inst @('/MERGETASKS=!desktopicon')) -eq 0)
  C 'R10 no desktop shortcut when the task is off' (-not (Test-Path $desk))
  C 'R10 Start menu shortcut still created' (Test-Path $menu)
  C 'R10 second silent install exits 0' ((Inst) -eq 0)
  C 'R10 desktop shortcut stays off after an update' (-not (Test-Path $desk))
  # Review L1: a shortcut the user deleted by hand does not come back on a silent update; one that is there stays.
  Reset
  C 'R10 L1 fresh silent install creates the shortcut' ((Inst) -eq 0 -and (Test-Path $desk))
  C 'R10 L1 a silent update keeps an existing shortcut' ((Inst) -eq 0 -and (Test-Path $desk))
  Remove-Item -Force $desk -ErrorAction SilentlyContinue
  C 'R10 L1 silent update after the shortcut was deleted exits 0' ((Inst) -eq 0)
  C 'R10 L1 a deleted desktop shortcut stays deleted after a silent update' (-not (Test-Path $desk))
  # R8: uninstall leaves nothing behind in the install folder; settings stay
  foreach ($n in 'update-error.txt','.IPbind-update-helper-x.exe','IPbind-Installer-v2.3.161b-beta.exe.abc.new','IPbind.exe.abc.new','IPbind Beta.exe.abc.new','.IPbind-write-q.tmp') { Set-Content (Join-Path $app $n) 'x' }
  Set-Content (Join-Path $data 'keepme.txt') 'x'
  C 'R8 silent uninstall (no /REMOVEDATA) exits 0' ((Uninst) -eq 0)
  C 'R8 install folder is gone' (-not (Test-Path $app)) ((Get-ChildItem $app -Force -ea SilentlyContinue | ForEach-Object Name) -join ',')
  C 'R8 settings folder stays without /REMOVEDATA' (Test-Path (Join-Path $data 'keepme.txt'))
  # R9: the uninstall prompt warns about a pending DNS-registration record
  Reset
  Inst | Out-Null
  $t0 = PromptTexts
  C 'R9 no record: no warning' ($t0 -notmatch 'still has a record of changes') $t0
  Set-Content (Join-Path $data 'dns-register-test.txt') 'both'
  $t1 = PromptTexts
  C 'R9 only dns-register-*.txt: warning shown' ($t1 -match 'still has a record of changes') $t1
  Remove-Item (Join-Path $data 'dns-register-test.txt') -Force
  Set-Content (Join-Path $data 'keep-dhcp-test.txt') 'x'
  $t2 = PromptTexts
  C 'R9 keep-dhcp-*.txt still warns' ($t2 -match 'still has a record of changes') $t2
}
finally { Restore $m }
$fails = @(Select-String -Path $log -Pattern '^\[[^\]]*\] FAIL').Count
$passes = @(Select-String -Path $log -Pattern '^\[[^\]]*\] PASS').Count
L "INSTALLER_CHOICES pass=$passes fail=$fails"
if ($fails -gt 0 -or $passes -lt 18) { exit 1 }
exit 0