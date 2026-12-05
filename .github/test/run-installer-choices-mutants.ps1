# 2.3.163 (R1, R8, R9, R10): builds the real installer and mutant installers from
# installer\IPbind.iss and runs installer-choices.ps1 on each. The real one must
# PASS (control) and every mutant must FAIL the named check. Each mutant must
# really change the script (a no-op mutation throws). Run from the repo root.
param([Parameter(Mandatory=$true)][string]$ExePath, [string]$IsccPath, [string]$Work = 'dist-choices', [string]$Out = 'choices-out')
$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
$issPath = Join-Path $root 'installer\IPbind.iss'
$text = [IO.File]::ReadAllText($issPath)
$muts = @(
  # Both R1 pieces together are the original bug. Either alone is covered by the other for a
  # silent run (the Tasks-page step also reselects the task), so the single-piece mutants are equivalent.
  @{ n = 'R1: a silent update ignores the About choice (both fix pieces removed)'; re = @("if WizardSilent and ExistingUpdateMode\(Existing\) then\r?\n[^\r\n]*\r?\n\s*else if WizardIsTaskSelected", "(?s)  if \(CurPageID = wpSelectTasks\) and \(not TasksSeeded\) and ExistingUpdateMode\(M\) then\r?\n  begin\r?\n.*?\r?\n  end;\r?\n"); to = @('if WizardIsTaskSelected', ''); want = 'R1 About "manual" survives a silent update' },
  @{ n = 'R10: desktop shortcut is unconditional again'; re = '; Tasks: desktopicon'; to = ''; want = 'R10 no desktop shortcut when the task is off' },
  @{ n = 'R10 (L1): KeepDesktopIcon always true, a deleted shortcut comes back'; re = 'Result := not \(WizardSilent and IsUpgradeInstall and not DesktopLnkAtStart\);'; to = 'Result := True;'; want = 'R10 L1 a deleted desktop shortcut stays deleted after a silent update' },
  @{ n = 'R8: leftovers only removed with remove-data'; re = "(?m)^\s+DeleteAppLeftovers;\r?\n"; to = ''; want = 'R8 install folder is gone' },
  @{ n = 'R8: real staging name IPbind-Installer-v*.new not matched'; re = "(?m)^\s+DeletePattern\(AppDir \+ '\\IPbind-Installer-v\*\.exe\.\*\.new'\);\r?\n"; to = ''; want = 'R8 install folder is gone' },
  @{ n = 'R9: dns-register record is not looked for'; re = "dns-register-\*\.txt"; to = 'dns-register-NOPE-*.txt'; want = 'R9 only dns-register-*.txt: warning shown' }
)
$work = Join-Path $root $Work; $out = Join-Path $root $Out
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $work, $out | Out-Null
function BuildInst([string]$iss, [string]$dest) {
  $d = Join-Path $work ([IO.Path]::GetFileNameWithoutExtension($dest))
  $a = @('-NoProfile','-File',(Join-Path $root 'Build-Installer.ps1'),'-Channel','beta','-ExePath',$ExePath,'-OutputDirectory',$d,'-IssFile',$iss)
  if ($IsccPath) { $a += @('-IsccPath', $IsccPath) }
  & powershell @a *> (Join-Path $work "build-$([IO.Path]::GetFileName($dest)).txt")
  if ($LASTEXITCODE -ne 0) { throw "installer build failed for $dest" }
  $f = @(Get-ChildItem $d -Filter 'IPbind-Installer-v*.exe')
  if ($f.Count -ne 1) { throw "expected one installer in $d" }
  Move-Item -Force $f[0].FullName $dest
}
$fail = 0
$real = Join-Path $work 'real.exe'
BuildInst $issPath $real
& powershell -NoProfile -File (Join-Path $PSScriptRoot 'installer-choices.ps1') -Installer $real -Out $out -Tag real
if ($LASTEXITCODE -eq 0) { Write-Host 'PASS control: the real installer passes every check' } else { Write-Host "FAIL control: the real installer fails installer-choices ($LASTEXITCODE)"; $fail++ }
$i = 0
foreach ($m in $muts) {
  $i++
  $mt = $text; $res = @($m.re); $tos = @($m.to); for ($k = 0; $k -lt $res.Count; $k++) { $before = $mt; $mt = [regex]::Replace($mt, $res[$k], $tos[$k]); if ($mt -eq $before) { throw "mutant '$($m.n)': pattern $k did not match, the mutation is a no-op" } }
  if ($mt -eq $text) { throw "mutant '$($m.n)': the pattern did not match, the mutation is a no-op" }
  $tmpIss = Join-Path $root "installer\IPbind-mutant-choices-$i.iss"
  [IO.File]::WriteAllText($tmpIss, $mt)
  try { BuildInst $tmpIss (Join-Path $work "mutant$i.exe") } finally { Remove-Item -Force $tmpIss -ErrorAction SilentlyContinue }
  if ((Get-FileHash (Join-Path $work "mutant$i.exe")).Hash -eq (Get-FileHash $real).Hash) { throw "mutant '$($m.n)' is byte-identical to the real installer" }
  & powershell -NoProfile -File (Join-Path $PSScriptRoot 'installer-choices.ps1') -Installer (Join-Path $work "mutant$i.exe") -Out $out -Tag "m$i"
  $code = $LASTEXITCODE
  $hit = @(Select-String -Path (Join-Path $out "installer-choices-m$i.txt") -SimpleMatch -Pattern ('FAIL ' + $m.want)).Count
  if ($code -ne 0 -and $hit -ge 1) { Write-Host "PASS mutant killed: $($m.n) (FAIL $($m.want))" }
  else { Write-Host "FAIL mutant SURVIVED: $($m.n) (exit $code, named check failed: $hit)"; $fail++ }
}
if ($fail -gt 0) { Write-Host "INSTALLER CHOICE MUTATION CHECKS: FAIL ($fail)"; exit 1 }
Write-Host 'INSTALLER CHOICE MUTATION CHECKS: PASS'; exit 0