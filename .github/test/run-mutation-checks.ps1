# Mutation checks (2.3.156, gilfoyle L2): each test must FAIL on a known-bad
# copy of the code, so "it catches the bug" is reproducible from the repo and
# visible in CI logs. Every mutant is built in a scratch copy; the repo is never
# changed. A mutant whose target text is missing fails this script (so a stale
# mutation can't pass silently). Run after run-apply-safety-tests.ps1 (it needs
# Version-beta-test.cs / Version-prod-test.cs) from the repo root:
#   powershell -NoProfile -File .github\test\run-mutation-checks.ps1
param([switch]$SkipGuard)
$ErrorActionPreference = 'Stop'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$root = (Get-Location).Path
foreach ($f in 'IPbind.cs', 'Version-beta-test.cs', 'Version-prod-test.cs') {
  if (-not (Test-Path (Join-Path $root $f))) { throw "missing $f (run run-apply-safety-tests.ps1 first)" }
}
. (Join-Path $PSScriptRoot 'TestScratch.ps1')
$work = New-IPbindScratchDir -Name 'mutants'
$script:bad = 0
$src = ([IO.File]::ReadAllText((Join-Path $root 'IPbind.cs'))) -replace "`r`n", "`n"

function Mutate([string]$text, [string]$from, [string]$to, [string]$name) {
  $from = $from -replace "`r`n", "`n"; $to = $to -replace "`r`n", "`n"
  if (-not $text.Contains($from)) { Write-Host "ERROR mutant '$name': target text not found"; $script:bad++; return $null }
  return $text.Replace($from, $to)
}

# 2.3.163 (R7): build and run <test> against <source> in its own scratch folder.
# Returns @{ Compiled; Code; Fails } where Fails are the test's own FAIL lines.
function Run-TestOn([string]$d, [string]$test, [string]$chan, [string]$source) {
  New-Item -ItemType Directory -Force $d | Out-Null
  [IO.File]::WriteAllText((Join-Path $d 'IPbind.cs'), $source)
  Copy-Item (Join-Path $root "Version-$chan-test.cs") $d
  Copy-Item (Join-Path $root ".github\test\$test.cs") $d
  $exe = Join-Path $d 'mutant.exe'
  $cscOut = & $csc /nologo /target:exe "/out:$exe" "/main:IPbindTest.$test" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Windows.Forms.dll `
    (Join-Path $d 'IPbind.cs') (Join-Path $d "Version-$chan-test.cs") (Join-Path $d "$test.cs") (Join-Path $root '.github\test\TestScratch.cs') 2>&1
  if ($LASTEXITCODE -ne 0) { $cscOut | ForEach-Object { Write-Host "  $_" }; return @{ Compiled = $false; Code = $null; Fails = @() } }
  Push-Location $d
  # A crashing mutant writes to stderr; with 'Stop' PowerShell 5.1 would turn that into
  # a terminating error and end the whole run, so read the output with 'Continue'.
  $eap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
  try { $out = & $exe 2>&1; $code = $LASTEXITCODE } finally { $ErrorActionPreference = $eap; Pop-Location }
  $fails = @($out | ForEach-Object { "$_" } | Where-Object { $_ -match '^FAIL[: ]' })
  return @{ Compiled = $true; Code = $code; Fails = $fails }
}

# 2.3.163 (R7): the unmutated code must pass each (test, channel) pair once, so a
# crash or a broken channel can never be counted as "killed".
$script:controls = @{}
function Ensure-Control([string]$test, [string]$chan) {
  $k = "$test|$chan"
  if ($script:controls.ContainsKey($k)) { return $script:controls[$k] }
  $r = Run-TestOn (Join-Path $work ("control-$test-$chan")) $test $chan $src
  $ok = $r.Compiled -and $r.Code -eq 0
  if ($ok) { Write-Host "PASS control: $test $chan passes on the real code" }
  else { Write-Host "ERROR control failed: $test $chan (compiled=$($r.Compiled) exit $($r.Code))"; $script:bad++ }
  $script:controls[$k] = $ok
  return $ok
}

# A mutant counts as killed only when the test exits 1 with at least one of its own
# FAIL lines (an assertion), never for a crash or any other nonzero exit.
function Test-Mutant([string]$name, [string]$test, [string]$chan, [string]$mutated) {
  # 2.3.163: beta and prod of the same mutant used to share one folder (name only),
  # so csc CS0016-failed the second channel when mutant.exe was still open.
  $d = Join-Path $work (($name -replace '[^A-Za-z0-9]+', '-') + '-' + $chan)
  return Run-TestOn $d $test $chan $mutated
}

# Compiles <test> against a mutated IPbind.cs and expects an assertion failure.
function Expect-Killed([string]$name, [string]$test, [string]$chan, [string]$mutated) {
  if ($mutated -eq $null) { return }
  if (-not (Ensure-Control $test $chan)) { Write-Host "ERROR mutant '$name' not judged (control failed)"; $script:bad++; return }
  $r = Test-Mutant $name $test $chan $mutated
  if (-not $r.Compiled) { Write-Host "ERROR mutant '$name' did not compile"; $script:bad++; return }
  if ($r.Code -eq 1 -and $r.Fails.Count -gt 0) { Write-Host "PASS mutant killed: $name ($test $chan; $($r.Fails[0]))" }
  elseif ($r.Code -eq 0) { Write-Host "FAIL mutant survived: $name ($test $chan passed on bad code)"; $script:bad++ }
  else { Write-Host "FAIL mutant not killed by an assertion: $name ($test $chan exit $($r.Code), no FAIL line)"; $script:bad++ }
}

# 2.3.163 (R7): expected negative. A mutant that crashes must NOT be counted as killed.
function Expect-NotAssertionKill([string]$name, [string]$test, [string]$chan, [string]$mutated) {
  if ($mutated -eq $null) { return }
  $r = Test-Mutant $name $test $chan $mutated
  if (-not $r.Compiled) { Write-Host "ERROR mutant '$name' did not compile"; $script:bad++; return }
  if ($r.Code -ne 0 -and -not ($r.Code -eq 1 -and $r.Fails.Count -gt 0)) { Write-Host "PASS harness: crash mutant '$name' is not counted as killed ($test $chan exit $($r.Code))" }
  else { Write-Host "FAIL harness: crash mutant '$name' was judged as an assertion kill or a pass ($test $chan exit $($r.Code))"; $script:bad++ }
}

# 1. RefreshCrashTest: the verbatim 2.3.153 startup order (no InitWinForms
# first; EnableVisualStyles + SetCompatibleTextRenderingDefault after the
# refresh, outside any try/catch). Just moving InitWinForms is NOT enough to
# crash, because InitWinForms catches the exception itself.
$m1 = Mutate $src "                InitWinForms();`n                if (UpdateChecker.TryRunApplyUpdate(args)) return;" "                if (UpdateChecker.TryRunApplyUpdate(args)) return;" 'old-main-order'
if ($m1) { $m1 = Mutate $m1 "                if (UpdateChecker.TryStartUninstallerRefresh()) return;`n`n                runMainWindow();" "                if (UpdateChecker.TryStartUninstallerRefresh()) return;`n`n                Application.EnableVisualStyles();`n                Application.SetCompatibleTextRenderingDefault(false);`n                runMainWindow();" 'old-main-order' }
foreach ($c in 'beta', 'prod') { Expect-Killed "refresh-crash old 2.3.153 Main order" 'RefreshCrashTest' $c $m1 }

# 2. UninstallerRefreshGateTest: the launch-check gate removed (M2).
$m2 = Mutate $src 'if (!LaunchCheckEnabled(Path.Combine(settings, "update-check.txt")))' 'if (false && !LaunchCheckEnabled(Path.Combine(settings, "update-check.txt")))' 'gate-removed'
foreach ($c in 'beta', 'prod') { Expect-Killed 'refresh gate removed' 'UninstallerRefreshGateTest' $c $m2 }

# 2b. 2.3.163 (R3): other-user / OTS-elevated runs must never repair.
$mR3 = Mutate $src "installDirectory, out uninstallString))`n                return false;" "installDirectory, out uninstallString))`n                return true;" 'refresh-other-user'
foreach ($c in 'beta', 'prod') { Expect-Killed 'R3: other user (no HKCU key) triggers a repair' 'UpgradeUninstallerTest' $c $mR3 }

# 3. UninstallerRefreshGateTest: the failure marker never read (L3).
$m3 = Mutate $src 'if (SettingsStore.Exists(failedFile)' 'if (false && SettingsStore.Exists(failedFile)' 'marker-ignored'
Expect-Killed 'refresh failure marker ignored' 'UninstallerRefreshGateTest' 'beta' $m3

# 3b. 2.3.157 (gilfoyle M1): the 2.3.156 behavior, a stop-retrying marker on ANY
# failed refresh, must fail the retry rules in both channels (the transient
# failure must be retried at a later launch).
$m3b = Mutate $src 'if (IsNotFoundFailure(ex))' 'if (IsNotFoundFailure(ex) || ex != null)' 'marker-on-any-error'
foreach ($c in 'beta', 'prod') { Expect-Killed 'refresh marker written on any error (2.3.156 behavior)' 'UninstallerRefreshGateTest' $c $m3b }

# 3c. A 404 no longer stops retries.
$m3c = Mutate $src 'if (IsNotFoundFailure(ex))' 'if (false && IsNotFoundFailure(ex))' '404-not-final'
foreach ($c in 'beta', 'prod') { Expect-Killed 'refresh 404 does not stop retries' 'UninstallerRefreshGateTest' $c $m3c }

# 3d. No backoff: every launch after a transient failure hits GitHub again.
$m3d = Mutate $src 'if (RefreshRetryIsBackedOff(retryFile, DateTime.UtcNow))' 'if (false && RefreshRetryIsBackedOff(retryFile, DateTime.UtcNow))' 'no-backoff'
foreach ($c in 'beta', 'prod') { Expect-Killed 'refresh backoff removed' 'UninstallerRefreshGateTest' $c $m3d }

# 3e. The real download code loses the HTTP status (plain HttpRequestException).
$m3e = Mutate $src 'throw new DownloadStatusException(response.StatusCode);' 'throw new HttpRequestException("status " + (int)response.StatusCode);' 'status-lost'
foreach ($c in 'beta', 'prod') { Expect-Killed 'download loses the HTTP status' 'UninstallerRefreshGateTest' $c $m3e }

# 3f. 2.3.158 (gilfoyle N1): the repair deadline. Each mutant must fail the
# hang cases or the unchanged-normal-download checks in both channels.
$m3f = Mutate $src 'if (watch.SinceProgress >= RefreshDownloadTimeout) break;' '' 'no-deadline'
foreach ($c in 'beta', 'prod') { Expect-Killed 'repair deadline removed (a silent server freezes the launch)' 'UninstallerRefreshGateTest' $c $m3f }
$m3g = Mutate $src 'throw new TimeoutException(capped' 'throw new DownloadStatusException(HttpStatusCode.NotFound); throw new TimeoutException(capped' 'timeout-final'
foreach ($c in 'beta', 'prod') { Expect-Killed 'a repair timeout is treated as a final 404' 'UninstallerRefreshGateTest' $c $m3g }
$m3h = Mutate $src 'client.Timeout = TimeSpan.FromMinutes(15);' 'client.Timeout = TimeSpan.FromSeconds(30);' 'client-timeout'
foreach ($c in 'beta', 'prod') { Expect-Killed 'shared HttpClient timeout shortened (normal update download affected)' 'UninstallerRefreshGateTest' $c $m3h }
$m3j = Mutate $src 'age < RefreshBackoffFor(failures)' 'age < RefreshRetryBackoff' 'flat-backoff'
foreach ($c in 'beta', 'prod') { Expect-Killed 'repair backoff no longer grows with failures' 'UninstallerRefreshGateTest' $c $m3j }

# 3g. 2.3.159 (gilfoyle N4): the repair limit is a stall limit with an overall cap.
$m3k = Mutate $src 'if (watch != null) watch.Touch();' '' 'no-progress-reset'
foreach ($c in 'beta', 'prod') { Expect-Killed 'repair limit is total time again (progress does not reset it)' 'UninstallerRefreshGateTest' $c $m3k }
$m3l = Mutate $src 'if (watch.Elapsed >= RefreshTotalTimeout) { capped = true; break; }' '' 'no-total-cap'
foreach ($c in 'beta', 'prod') { Expect-Killed 'repair has no overall cap (a trickle never ends)' 'UninstallerRefreshGateTest' $c $m3l }
# 3g2. 2.3.160 (gilfoyle N7): the cap is 2 minutes; the old 5 minute cap must fail.
$m3m = Mutate $src 'RefreshTotalTimeout = TimeSpan.FromMinutes(2);' 'RefreshTotalTimeout = TimeSpan.FromMinutes(5);' 'cap-5min'
foreach ($c in 'beta', 'prod') { Expect-Killed 'repair cap back to 5 minutes (buttonless window held too long)' 'UninstallerRefreshGateTest' $c $m3m }

# 3i. 2.3.161 (Andy, Test-LAN run on 2.3.160b): ApplyRecordTest drives Apply and
# Return to DHCP against a fake adapter. Each 2.3.160 bug, put back, must fail it.
# 2.3.163: the pre-batch delete is gone (P1b); B1's bad code deletes the old record before the batch again.
$m4a = Mutate $src 'if (gwPlan != null && gwPlan.Dns1 != null && info != null) RememberDnsRegister(info.Guid);' 'if (old != null) DeleteRecord(info.Guid); if (gwPlan != null && gwPlan.Dns1 != null && info != null) RememberDnsRegister(info.Guid);' 'record-deleted-after-save'
# 2.3.162: Apply now saves the record again after the batch (X2), so this mutant also deletes after that save.
if ($m4a) { $m4a = Mutate $m4a "            if (rec != null && after != null) PruneCarried(rec, carried, after, info.Guid);`n" "            if (rec != null && after != null) PruneCarried(rec, carried, after, info.Guid);`n            if (old != null) DeleteRecord(info.Guid);`n" 'record-deleted-after-second-save' }
Expect-Killed 'B1: a second Keep DHCP Apply deletes the record it just saved' 'ApplyRecordTest' 'beta' $m4a
$m4b = Mutate $src '(register != null ? " register=" + register : "")' '""' 'register-not-restored'
Expect-Killed 'B2: Return to DHCP leaves DNS registration at none' 'ApplyRecordTest' 'beta' $m4b
$m4c = Mutate $src 'foreach (string[] e in r.Addresses) if (on.Contains(e[0])) p.Addresses.Add(e);' 'foreach (string[] e in r.Addresses) p.Addresses.Add(e);' 'stale-record-deletes'
Expect-Killed "B3: a stale record deletes addresses that are gone ('Element not found')" 'ApplyRecordTest' 'beta' $m4c
$m4d = Mutate $src 'Log(InsideDhcpNetworkLog(e[0], lease[2]), "WARN");' '' 'no-inside-warning'
Expect-Killed 'B4: no inside-the-DHCP-network warning' 'ApplyRecordTest' 'beta' $m4d
$m4e = Mutate $src 'if (!used.Contains(e[0])) kept.Add(e);' 'kept.Add(e);' 'in-use-not-skipped'
Expect-Killed 'B4: an address already in use is applied anyway' 'ApplyRecordTest' 'beta' $m4e

# 3j. 2.3.162 (gilfoyle N11): a saved DNS registration must not outlive its DNS.
# (a) the Keep DHCP Return forgets it only when that undo changed DNS; (b) an Apply
# without DNS leaves the value an earlier Apply saved.
$m5a = Mutate $src "                ForgetDnsRegister(info.Guid);`n                Log(`"  DHCP stayed on the whole time.`", `"OK`");" "                if (undo.DnsChanged) ForgetDnsRegister(info.Guid);`n                Log(`"  DHCP stayed on the whole time.`", `"OK`");" 'forget-only-if-dns-changed'
Expect-Killed 'N11: Keep DHCP Return keeps a saved DNS registration unless it changed DNS' 'ApplyRecordTest' 'beta' $m5a
$m5b = Mutate $src 'if (proven && !(gwPlan != null && gwPlan.Dns1 != null) && ((old != null && old.DnsChanged) || (keep && !info.Dhcp)) && !(rec != null && rec.DnsChanged)) ForgetDnsRegister(info.Guid);' '' 'apply-keeps-saved-dns'
Expect-Killed 'N11: an Apply without DNS leaves the DNS registration an earlier Apply saved' 'ApplyRecordTest' 'beta' $m5b

# 3k. 2.3.162 (gilfoyle's extra review of 161b): X1-X5 and T1, each put back, must fail ApplyRecordTest.
$m6a = Mutate $src "            if (dhcpOk && info != null)`n            {`n                if (rec != null) DeleteRecord(info.Guid);`n                ForgetDnsRegister(info.Guid);`n            }`n" '' 'x1-delete-after-check'
if ($m6a) { $m6a = Mutate $m6a "            // 2.3.162 (X1): the record and the saved DNS value are deleted only once DHCP is confirmed (below).`n" "            if (rec != null && info != null) DeleteRecord(info.Guid);`n            if (info != null) ForgetDnsRegister(info.Guid);`n" 'x1-delete-before-check' }
Expect-Killed 'X1: a failed static Return deletes the record and the saved DNS value' 'ApplyRecordTest' 'beta' $m6a
$m6b = Mutate $src 'KeepRecord carried = rec != null ? AddOldLive(rec, old, info) : null;' 'KeepRecord carried = null;' 'x2-no-union'
Expect-Killed 'X2: a failed Apply forgets the old addresses' 'ApplyRecordTest' 'beta' $m6b
$m6c = Mutate $src 'preHeld.Add(held);' '{ }' 'x3-no-preheld'
Expect-Killed 'X3: Return deletes an address the user set by hand' 'ApplyRecordTest' 'beta' $m6c
$m6d = Mutate $src 'undo.DnsChanged = SavedDnsRegister(info.Guid) != null;' '' 'x4-no-dns-undo'
Expect-Killed 'X4: Return without a record leaves DNS changed' 'ApplyRecordTest' 'beta' $m6d
$m6e = Mutate $src 'return (sawMode && sawDns) ? r : null;' 'return r;' 'x5-trust-cutoff'
Expect-Killed 'X5: a cut-off record is trusted' 'ApplyRecordTest' 'beta' $m6e
$m6f = Mutate $src 'if (path == null || SettingsStore.Exists(path)) return;' 'if (path == null) return;' 't1-no-first-original-guard'
Expect-Killed 'T1: the first saved DNS registration is overwritten by a second Apply' 'ApplyRecordTest' 'beta' $m6f

# 3l. 2.3.163 (P1-P4, gilfoyle's design): each fix put back must fail ApplyRecordTest.
$m7a = Mutate $src 'bool proven = after != null &&' 'bool proven = true ||' 'p1-proven-always'
Expect-Killed 'P1: undo information dropped without proof the batch ran' 'ApplyRecordTest' 'beta' $m7a
$m7b = Mutate $src 'if (gwPlan != null && gwPlan.Dns1 != null && info != null) RememberDnsRegister(info.Guid);' 'if (rec == null && old != null) DeleteRecord(info.Guid); if (gwPlan != null && gwPlan.Dns1 != null && info != null) RememberDnsRegister(info.Guid);' 'p1b-delete-before-batch'
Expect-Killed 'P1b: Static only Apply deletes the old Keep DHCP record before the batch' 'ApplyRecordTest' 'beta' $m7b
$m7c = Mutate $src 'if (preHeld.Contains(ip))' 'if (preHeld.Contains(ip) && !(gwPlan != null && ip == gwPlan.Ip))' 'p3-gateway-exception'
Expect-Killed "P3: the user's address that carries the gateway is recorded" 'ApplyRecordTest' 'beta' $m7c
$m7d = Mutate $src 'gwHeld = gwPlan != null &&' 'gwHeld = false &&' 'p3-gwheld-never'
Expect-Killed 'P3: a gateway already on the adapter is recorded' 'ApplyRecordTest' 'beta' $m7d
$m7e = Mutate $src '(remove it in Windows network settings).", "WARN");' '(remove it in Windows network settings).", "INFO");' 'p2-info-not-warn'
Expect-Killed 'P2: unknown ownership is only INFO' 'ApplyRecordTest' 'beta' $m7e
$m7f = Mutate $src 'else SaveRecord(info.Guid, new KeepRecord { Adapter = alias });' 'else DeleteRecord(info.Guid);' 'p4-no-empty-record'
Expect-Killed 'P4: a Return that leaves addresses deletes the record' 'ApplyRecordTest' 'beta' $m7f
$m8a = Mutate $src 'return Path.Combine(Environment.SystemDirectory, name + ".exe");' 'return name;' 'sysexe-bare'
Expect-Killed 'Item 8: netsh/ipconfig started by bare name' 'ApplyRecordTest' 'beta' $m8a

# 3m. 2.3.163 (security item 9): the update helper hardening. The helper checks,
# each put back, must fail UpdateHelperHardeningTest.
$h1 = Mutate $src "            RequireSignedUpdate(pending);`n            ProcessStartInfo setup = new ProcessStartInfo();" "            ProcessStartInfo setup = new ProcessStartInfo();" 'h1-installer-unsigned-ok'
Expect-Killed 'Item 9c: the installer update runs a pending file without checking its signature' 'UpdateHelperHardeningTest' 'beta' $h1
$h2 = Mutate $src "            RequireSignedUpdate(pending);`n            ReplaceTarget(pending, target);" "            ReplaceTarget(pending, target);" 'h2-exe-unsigned-ok'
Expect-Killed 'Item 9c: the exe update swaps in a pending file without checking its signature' 'UpdateHelperHardeningTest' 'beta' $h2
$h3 = Mutate $src "            CheckHelperArguments(pending, installDir, null, true);`n" '' 'h3-installer-no-placement'
Expect-Killed 'Item 9a: the installer update takes a staged file from any folder' 'UpdateHelperHardeningTest' 'beta' $h3
$h3b = Mutate $src "            CheckHelperArguments(pending, Path.GetDirectoryName(target), Path.GetFileName(target), false);`n" '' 'h3b-exe-no-placement'
Expect-Killed 'Item 9a: the exe update takes any target name' 'UpdateHelperHardeningTest' 'beta' $h3b
$h4 = Mutate $src '@"\A(IPbind\.exe|IPbind-Installer-v[0-9.]+b?(-beta)?\.exe)\.[0-9a-f]{32}\.new\z"' '@"\A.*\z"' 'h4-any-pending-name'
Expect-Killed 'Item 9a: any staged file name is accepted' 'UpdateHelperHardeningTest' 'beta' $h4
$h5 = Mutate $src "            if (!IsHelperCleanupTarget(helperPath, Application.ExecutablePath))`n                return;`n" '' 'h5-cleanup-any-file'
Expect-Killed 'Item 9d: --cleanup-update-helper deletes any file it is given' 'UpdateHelperHardeningTest' 'beta' $h5
$h6 = Mutate $src 'if (!IsRequiredSigner(signerName))' 'if (false)' 'h6-any-signer'
Expect-Killed 'Item 9c: a valid signature from any signer is accepted' 'UpdateHelperHardeningTest' 'beta' $h6
$h7 = Mutate $src 'if (trust != 0)' 'if (false)' 'h7-ignore-wvt'
Expect-Killed 'Item 9c: the WinVerifyTrust result is ignored' 'UpdateHelperHardeningTest' 'beta' $h7
$h8 = Mutate $src 'if (!HelperNameRegex.IsMatch(helperName ?? ""))' 'if (false)' 'h8-any-helper'
Expect-Killed 'Item 9b: any exe may act as the update helper' 'UpdateHelperHardeningTest' 'beta' $h8
$h9 = Mutate $src '|| string.Equals(targetFileName, "IPbind Beta.exe", StringComparison.Ordinal);' '|| true;' 'h9-any-target'
Expect-Killed 'Item 9a: any exe-update target name is accepted' 'UpdateHelperHardeningTest' 'beta' $h9
# 2.3.163 review round 2 (gilfoyle H1, M1, L3): Portable targets, the signer name.
$h10 = Mutate $src 'if (!installedName && !SignedExeTargetInHelperFolder(folder, targetFileName))' 'if (!installedName)' 'h10-name-only-whitelist'
Expect-Killed 'Item 9a (H1): the name-only whitelist is back, so a Portable copy cannot update' 'UpdateHelperHardeningTest' 'beta' $h10
$h11 = Mutate $src 'return check(target) == null;' 'return true;' 'h11-target-unsigned-ok'
Expect-Killed 'Item 9a (H1): an unsigned existing .exe is accepted as the update target' 'UpdateHelperHardeningTest' 'beta' $h11
$h12 = Mutate $src 'if (!SameFolder(helperDir, folder)) return false;' '' 'h12-target-any-folder'
Expect-Killed "Item 9a (H1): the target need not be in the helper's own folder" 'UpdateHelperHardeningTest' 'beta' $h12
$h13 = Mutate $src 'return string.Equals(simpleName, RequiredSignerName, StringComparison.Ordinal);' 'return simpleName != null && simpleName.IndexOf(RequiredSignerName, StringComparison.Ordinal) >= 0;' 'h13-signer-substring'
Expect-Killed 'Item 9c (L3): the signer name is a substring match again' 'UpdateHelperHardeningTest' 'beta' $h13
$h14 = Mutate $src 'public const string RequiredSignerName = "Andrew Rostad";' 'public const string RequiredSignerName = "Andrew Rostadx";' 'h14-signer-subject'
Expect-Killed 'Item 9c (M1): the required signer string does not match the real signer' 'UpdateHelperHardeningTest' 'beta' $h14
# 3h. 2.3.159 (gilfoyle N5): the update-test verdict script. check-update-verdict.ps1
# must fail against each broken copy (a free-text search that turns a harmless line into a
# false FAIL, a verdict that can never fail, one that passes a cut-short log).
function Expect-VerdictKilled([string]$name, [string]$mutated) {
  if ($mutated -eq $null) { return }
  $d = Join-Path $work ('verdict-' + ($name -replace '[^A-Za-z0-9]+', '-'))
  New-Item -ItemType Directory -Force $d | Out-Null
  $v = Join-Path $d 'Get-UpdateTestVerdict.ps1'
  [IO.File]::WriteAllText($v, $mutated)
  $null = & powershell -NoProfile -File (Join-Path $PSScriptRoot 'check-update-verdict.ps1') -Verdict $v 2>&1
  if ($LASTEXITCODE -ne 0) { Write-Host "PASS mutant killed: $name (check-update-verdict exit $LASTEXITCODE)" }
  else { Write-Host "FAIL mutant survived: $name"; $script:bad++ }
}
$vsrc = ([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Get-UpdateTestVerdict.ps1'))) -replace "`r`n", "`n"
$mv1 = Mutate $vsrc 'if ($line -cmatch $m) { $bad += $line; break }' 'if ($line -match ''NO UPDATE|FAIL'') { $bad += $line; break }' 'free-text-search'
Expect-VerdictKilled 'verdict uses a case-insensitive free-text search (false FAIL on no update-error.txt)' $mv1
$mv2 = Mutate $vsrc 'if ($line -cmatch $m) { $bad += $line; break }' 'if ($false) { $bad += $line; break }' 'never-fails'
Expect-VerdictKilled 'verdict can never fail (a real FAIL is masked)' $mv2
$mv3 = Mutate $vsrc 'if ($done.Count -eq 0)' 'if ($false)' 'no-done'
Expect-VerdictKilled 'verdict passes a log with no closing done line' $mv3
# 2.3.160 (gilfoyle N8): the harness's "update-error.txt: <text>" line is a failure,
# and -ExpectVersion is required.
$mv4 = Mutate $vsrc ",`n  (`$stamp + 'update-error\.txt: ')" '' 'no-update-error-marker'
Expect-VerdictKilled 'verdict passes a log whose update-error.txt line has text' $mv4
$mv5 = Mutate $vsrc '[Parameter(Mandatory = $true)][ValidateNotNullOrEmpty()][string]$ExpectVersion' '[string]$ExpectVersion' 'version-optional'
Expect-VerdictKilled 'verdict runs without -ExpectVersion' $mv5

# 7. The installer's IPBIND_SKIP_UPDATE_PING block (2.3.157, gilfoyle L2): its
# mutant needs the real wizard, so it runs in the UI suite, not here. The
# 'installer-manual-mutant' suite builds the installer from IPbind.iss with that
# block removed (build-installer-mutant.ps1) and requires the same
# installer-checkboxes.ps1 check that passes on the real installer to FAIL with
# "installer saved update-check.txt = 'auto', want 'manual'".

# 4. UpdatePingSkipTest: the env check removed (2.3.155).
$m4 = Mutate $src 'get { return Environment.GetEnvironmentVariable("IPBIND_SKIP_UPDATE_PING") == "1"; }' 'get { return false; }' 'skip-removed'
foreach ($c in 'beta', 'prod') { Expect-Killed 'ping skip removed' 'UpdatePingSkipTest' $c $m4 }

# 4b. 2.3.163 (R7): harness self-check. A mutant that only crashes (unhandled exception,
# no FAIL line) must be reported as NOT killed by an assertion.
$mCrash = Mutate $src "        public static UpdateInfo Check()`n        {`n" "        public static UpdateInfo Check()`n        {`n            if (Environment.TickCount != 0 || true) throw new Exception(`"boom`");`n" 'crash-not-kill'
Expect-NotAssertionKill 'crash-not-kill' 'UpdatePingSkipTest' 'beta' $mCrash

# 4c. 2.3.167: a fallback portable reset must never delete the installed copy's settings.
$mReset = Mutate $src '                        if (Directory.Exists(dir)) Directory.Delete(dir, true);' '                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                        if (Directory.Exists(AppDataDir)) { foreach (string f in Directory.GetFiles(AppDataDir, "*.txt")) File.Delete(f); }' 'fallback-reset-deletes-installed'
foreach ($c in 'beta', 'prod') { Expect-Killed 'fallback reset deletes installed settings' 'SettingsStoreTest' $c $mReset }

# 4d. 2.3.167b: the portable fallback must not write the installed copy's AppData files.
$mMap = Mutate $src '                return Path.Combine(FallbackDir, Path.GetFileName(full));' '                return path;' 'fallback-writes-installed-files'
foreach ($c in 'beta', 'prod') { Expect-Killed 'fallback writes installed settings files' 'SettingsStoreTest' $c $mMap }

# 5. Prod privacy guard: a real prod build from a temp copy. The unmutated copy
# must pass; each wording mutant must fail.
if (-not $SkipGuard) {
  $guard = Join-Path $root '.github\test\check-prod-privacy.ps1'
  function Guard-Case([string]$name, [string]$csText, [scriptblock]$fix, [bool]$expectPass) {
    if ($csText -eq $null) { return }
    $d = Join-Path $work ('guard-' + ($name -replace '[^A-Za-z0-9]+', '-'))
    New-Item -ItemType Directory -Force (Join-Path $d 'installer') | Out-Null
    foreach ($f in 'Build-Exe.ps1', 'app.manifest', 'app.ico', 'app-beta.ico', 'LICENSE') { Copy-Item (Join-Path $root $f) $d }
    Copy-Item (Join-Path $root 'installer\*') (Join-Path $d 'installer')
    [IO.File]::WriteAllText((Join-Path $d 'IPbind.cs'), $csText)
    if ($fix) { & $fix $d }
    Push-Location $d
    try { $null = & (Join-Path $d 'Build-Exe.ps1') -Channel prod 6>&1 2>&1 } finally { Pop-Location }
    if (-not (Test-Path (Join-Path $d 'IPbind.exe'))) { Write-Host "ERROR guard case '$name': prod build failed"; $script:bad++; return }
    $out = & powershell -NoProfile -File $guard -Exe (Join-Path $d 'IPbind.exe') -Iss (Join-Path $d 'installer\IPbind.iss') 2>&1
    $code = $LASTEXITCODE
    if ($expectPass) {
      if ($code -eq 0) { Write-Host "PASS guard passes the unmutated prod build ($name)" } else { Write-Host "FAIL guard failed the unmutated prod build ($name)"; $out | ForEach-Object { Write-Host "  $_" }; $script:bad++ }
    } else {
      $why = (@($out | Where-Object { "$_" -like 'FAIL *' }) | Select-Object -First 2) -join '; '
      if ($code -ne 0) { Write-Host "PASS guard fails mutant: $name ($why)" } else { Write-Host "FAIL guard passed mutant: $name"; $script:bad++ }
    }
  }
  Guard-Case 'control (no mutation)' $src $null $true
  Guard-Case 'About drops region from prod line' (Mutate $src 'It counts only the country and region the request came from' 'It counts only the country the request came from' 'about-drops-region') $null $false
  Guard-Case 'prod About line names IPbind Beta' (Mutate $src 'const string PrivacyLine2 = "It counts only the country and region' 'const string PrivacyLine2 = "IPbind Beta counts only the country and region' 'about-beta') $null $false
  Guard-Case 'privacy.txt drops region' $src { param($d) $p = Join-Path $d 'installer\privacy.txt'; [IO.File]::WriteAllText($p, ([IO.File]::ReadAllText($p) -replace 'keeps only the country and region\.', 'keeps only the country.')) } $false
  Guard-Case 'privacy.txt one word changed' $src { param($d) $p = Join-Path $d 'installer\privacy.txt'; [IO.File]::WriteAllText($p, ([IO.File]::ReadAllText($p) -replace 'rough usage', 'usage')) } $false
  Guard-Case 'prod installer shows privacy-beta.txt' $src { param($d) $p = Join-Path $d 'installer\IPbind.iss'; $t = [IO.File]::ReadAllText($p); [IO.File]::WriteAllText($p, ($t -replace '(?m)^InfoBeforeFile=privacy\.txt', 'InfoBeforeFile=privacy-beta.txt')) } $false
}


# 6. 2.3.167b WPF Beta mutants: WpfFoundationTest must kill each regression.
function Test-WpfMutant([string]$name, [string]$relFile, [string]$find, [string]$replace) {
  $d = Join-Path $work ('wpf-mut-' + ($name -replace '[^A-Za-z0-9]+', '-'))
  New-Item -ItemType Directory -Force $d | Out-Null
  Copy-Item -Recurse -Force (Join-Path $root 'wpf') (Join-Path $d 'wpf')
  Copy-Item -Force (Join-Path $root 'IPbind.cs') (Join-Path $d 'IPbind.cs')
  # The dark-dialog baseline fixtures live in the repo; the baseline check looks for them above the exe.
  New-Item -ItemType Directory -Force (Join-Path $d '.github\test\fixtures') | Out-Null
  Copy-Item -Recurse -Force (Join-Path $root '.github\test\fixtures\dark-warning-baselines') (Join-Path $d '.github\test\fixtures\dark-warning-baselines')
  $target = Join-Path $d $relFile
  $orig = [IO.File]::ReadAllText($target)
  # Working copies may use CRLF; mutation patterns use LF.
  $orig = $orig -replace "`r`n", "`n"
  $mutText = Mutate $orig $find $replace $name
  if ($mutText -eq $null) { return }
  [IO.File]::WriteAllText($target, $mutText)
  $bi = Join-Path $d 'TestBuildInfo.cs'
  @"
namespace IPbind {
  internal static class BuildInfo {
    public const string Version = "2.3.169";
    public const string Channel = "beta";
    public static readonly bool IsBeta = true;
    public static readonly string DisplayVersion = "2.3.169b";
    public const string AppName = "IPbind Beta";
    public const string ReleaseTag = "beta";
  }
}
"@ | Set-Content -Path $bi -Encoding UTF8
  $wpfDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'
  $wpfFiles = Get-ChildItem (Join-Path $d 'wpf') -Filter '*.cs' -Recurse | Where-Object { $_.Name -ne 'WpfProgram.cs' } | Select-Object -ExpandProperty FullName
  $srcArgs = @((Join-Path $d 'IPbind.cs'), $bi, (Join-Path $root '.github\test\WpfFoundationTest.cs')) + $wpfFiles
  $exe = Join-Path $d 'WpfFoundationTest.exe'
  $r1 = '/resource:' + (Join-Path $d 'wpf\Themes\ThemeDark.xaml') + ',IPbind.wpf.Themes.ThemeDark.xaml'
  $r2 = '/resource:' + (Join-Path $d 'wpf\Themes\ThemeLight.xaml') + ',IPbind.wpf.Themes.ThemeLight.xaml'
  $r3 = '/resource:' + (Join-Path $d 'wpf\Themes\Styles.xaml') + ',IPbind.wpf.Themes.Styles.xaml'
  $r4 = '/resource:' + (Join-Path $root 'app.ico') + ',IPbind.app.ico'
  $comp = & $csc /nologo /target:exe /platform:x64 /optimize- /main:IPbindTest.WpfFoundationTest /define:BETA /define:IPBIND_WPF /out:$exe $r1 $r2 $r3 $r4 /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.Net.Http.dll /r:System.Xaml.dll /r:"$wpfDir\PresentationCore.dll" /r:"$wpfDir\PresentationFramework.dll" /r:"$wpfDir\WindowsBase.dll" $srcArgs 2>&1
  if ($LASTEXITCODE -ne 0 -or -not (Test-Path $exe)) { Write-Host "ERROR WPF mutant '$name' did not compile"; $script:bad++; return }
  $out = & $exe 2>&1
  $code = $LASTEXITCODE
  $fails = @($out | Where-Object { "$_" -like 'FAIL *' })
  if ($code -eq 1 -and $fails.Count -gt 0) {
    Write-Host "PASS killed WPF mutant: $name ($($fails[0]))"
  } else {
    Write-Host "FAIL WPF mutant survived: $name (exit $code)"
    $script:bad++
  }
}
Test-WpfMutant 'WPF accent color changed' 'wpf\Themes\ThemeDark.xaml' '#195AA0' '#FF00FF'
Test-WpfMutant 'WPF SettingsWindow height clips Gateway card' 'wpf\Views\SettingsView.cs' 'DefaultHeight = 600;' 'DefaultHeight = 490;'
Test-WpfMutant 'WPF About deferred privacy prompt reverted' 'wpf\ViewModels\AboutViewModel.cs' 'if (uiInvoke != null) uiInvoke(ask);' 'if (uiInvoke != null) ask();'
Test-WpfMutant 'WPF status bar Apply text reverted to Ready' 'wpf\ViewModels\MainWindowViewModel.cs' 'OK - Static IPs applied' 'Ready.'
Test-WpfMutant 'WPF C1 About update service unwired' 'wpf\Views\MainWindow.cs' 'updateService: updateSvc,' 'updateService: null,'
Test-WpfMutant 'WPF C2 update-check writes 0 instead of manual' 'wpf\Services\ISettingsAppService.cs' 'value ? "auto" : "manual"' 'value ? "1" : "0"'
Test-WpfMutant 'WPF H3 AdapterMemory MAC check bypassed' 'wpf\ViewModels\MainWindowViewModel.cs' 'AdapterMemory.Resolve(savedName, savedMac, visible, hidden, out reason)' 'AdapterMemory.Resolve(savedName, null, visible, hidden, out reason)'
Test-WpfMutant 'WPF H4 Personalize registry path missing backslashes' 'wpf\Infrastructure\ThemeManager.cs' 'Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' 'SoftwareMicrosoftWindowsCurrentVersionThemesPersonalize'
Test-WpfMutant 'WPF M2 OpenStorageFolder unquoted path' 'wpf\Services\ISettingsAppService.cs' '"\"" + dir + "\""' 'dir'
Test-WpfMutant 'WPF M3 title bar forces dark mode in Light theme' 'wpf\Infrastructure\ThemeManager.cs' 'theme == AppTheme.Dark ? 1 : 0' '1'
# 8. 2.3.169b (gilfoyle M2/L5): launch update banner sync, risk-icon centering, startup-error fallback.
Test-WpfMutant 'WPF launch update banner not synced to the view' 'wpf\Views\MainWindowView.cs' ('            else if (e.PropertyName == "UpdateBannerVisible" || e.PropertyName == "UpdateBannerText" || e.PropertyName == "UpdateActionText")' + [char]10 + '                SyncUpdateBanner();' + [char]10) ''
Test-WpfMutant 'WPF risk icons not centered on their whole two-line text groups' 'wpf\Views\Dialogs\PopupViews.cs' ('                if (Math.Abs(delta) > 0.001) shift.Y += delta;' + [char]10) ''
Test-WpfMutant 'WPF startup error fallback MessageBox removed' 'wpf\WpfProgram.cs' ('                        MessageBox.Show(ex.ToString(), BuildInfo.AppName + " error", MessageBoxButton.OK, MessageBoxImage.Error);' + [char]10) ''

# 7. H1 no-global-input guard mutant: injecting SetCursorPos into run-wpf-uia.ps1 must fail the guard.
$h1Guard = Join-Path $root '.github\test\check-no-global-input.ps1'
& powershell -NoProfile -File $h1Guard -ScriptPath (Join-Path $root '.github\test\run-wpf-uia.ps1') | Out-Null
if ($LASTEXITCODE -eq 0) { Write-Host 'PASS control: no-global-input guard passes on real run-wpf-uia.ps1' } else { Write-Host 'FAIL control: no-global-input guard failed on real run-wpf-uia.ps1'; $script:bad++ }
$h1Mut = Join-Path $work 'run-wpf-uia-mut.ps1'
[IO.File]::WriteAllText($h1Mut, ([IO.File]::ReadAllText((Join-Path $root '.github\test\run-wpf-uia.ps1')) + ("`n[void][WpfUiaNative]::Set" + "CursorPos(0, 0)`n")))
& powershell -NoProfile -File $h1Guard -ScriptPath $h1Mut | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Host 'PASS killed H1 mutant: Set' + 'CursorPos injected into run-wpf-uia.ps1' } else { Write-Host 'FAIL H1 mutant survived: Set' + 'CursorPos not caught by guard'; $script:bad++ }

# 9. 2.3.169b (gilfoyle M2): installer folder-ownership and uninstall-preservation mutants.
# Each mutant installer is built from a scratch copy of the repo and run through
# run-uninstall-reinstall.ps1, which must fail on it.
$isccCandidates = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe")
$iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { Write-Host 'ERROR installer mutants: ISCC.exe not found'; $script:bad++ }
elseif (-not (Test-Path (Join-Path $root 'IPbind.exe'))) { Write-Host 'ERROR installer mutants: IPbind.exe not built'; $script:bad++ }
else {
  function Installer-Mutant([string]$name, [string]$from, [string]$to, [switch]$Control) {
    $d = Join-Path $work ('iss-mut-' + ($name -replace '[^A-Za-z0-9]+', '-'))
    New-Item -ItemType Directory -Force $d | Out-Null
    foreach ($item in Get-ChildItem -Force $root) {
      if ($item.Name -in '.git', 'scratch', 'dist') { continue }
      Copy-Item -Recurse -Force $item.FullName (Join-Path $d $item.Name)
    }
    if (-not $Control) {
      $iss = Join-Path $d 'installer\IPbind.iss'
      $t = ([IO.File]::ReadAllText($iss)) -replace "`r`n", "`n"
      $m = Mutate $t ($from -replace "`r`n", "`n") ($to -replace "`r`n", "`n") $name
      if ($m -eq $null) { return }
      [IO.File]::WriteAllText($iss, $m)
    }
    $outDir = Join-Path $d 'mut-dist'
    & powershell -NoProfile -File (Join-Path $d 'Build-Installer.ps1') -Channel beta -ExePath (Join-Path $d 'IPbind.exe') -OutputDirectory $outDir -IsccPath $iscc *> (Join-Path $d 'build.log')
    $inst = Get-ChildItem $outDir -Filter 'IPbind-Installer-*-beta.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $inst) { Write-Host "ERROR installer mutant '$name' did not build"; $script:bad++; return }
    $w = Join-Path $d 'run'
    $out = & powershell -NoProfile -File (Join-Path $d '.github\test\run-uninstall-reinstall.ps1') -NewInstaller $inst.FullName -Work $w 2>&1
    $code = $LASTEXITCODE
    $fails = @($out | ForEach-Object { "$_" } | Where-Object { $_ -match 'FAIL ' })
    if ($Control) {
      if ($code -eq 0) { Write-Host 'PASS control: uninstall/reinstall checks pass on the real installer' } else { Write-Host "ERROR control: uninstall/reinstall checks failed on the real installer ($($fails -join '; ')) "; $script:bad++ }
    } elseif ($code -ne 0 -and $fails.Count -gt 0) { Write-Host "PASS killed installer mutant: $name ($($fails[0].Trim()))" }
    else { Write-Host "FAIL installer mutant survived: $name (exit $code)"; $script:bad++ }
  }
  Installer-Mutant 'control' '' '' -Control
  Installer-Mutant 'folder ownership always true' ('function FolderIsEmptyOrOwned(const Dir: String): Boolean;' + [char]10 + 'var' + [char]10) ('function FolderIsEmptyOrOwned(const Dir: String): Boolean;' + [char]10 + 'begin' + [char]10 + '  Result := True;' + [char]10 + '  Exit;' + [char]10 + 'end;' + [char]10 + 'function FolderIsEmptyOrOwnedUnused(const Dir: String): Boolean;' + [char]10 + 'var' + [char]10)
  Installer-Mutant 'generic file names count as install evidence' '    Result := FolderIsEmpty(Dir);' '    Result := True;'
  Installer-Mutant 'uninstall deletes the install folder recursively' '      if RemoveDir(AppDir) then' '      if DelTree(AppDir, True, True, True) then'
}
for ($i = 0; $i -lt 10; $i++) { try { Remove-Item -Recurse -Force $work -ErrorAction Stop; break } catch { Start-Sleep -Milliseconds 500 } }
if ($script:bad -gt 0) { Write-Host "MUTATION CHECKS: FAIL ($script:bad)"; exit 1 }
Write-Host 'MUTATION CHECKS: PASS'
exit 0
