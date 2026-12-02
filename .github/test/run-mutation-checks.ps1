# Mutation checks (2.3.156, gilfoyle L2): each test must FAIL on a known-bad
# copy of the code, so "it catches the bug" is reproducible from the repo and
# visible in CI logs. Every mutant is built in a temp copy; the repo is never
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
$work = Join-Path $env:TEMP ('ipbind-mutants-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $work | Out-Null
$script:bad = 0
$src = ([IO.File]::ReadAllText((Join-Path $root 'IPbind.cs'))) -replace "`r`n", "`n"

function Mutate([string]$text, [string]$from, [string]$to, [string]$name) {
  $from = $from -replace "`r`n", "`n"; $to = $to -replace "`r`n", "`n"
  if (-not $text.Contains($from)) { Write-Host "ERROR mutant '$name': target text not found"; $script:bad++; return $null }
  return $text.Replace($from, $to)
}

# Compiles <test> against a mutated IPbind.cs and expects a nonzero exit.
function Expect-Killed([string]$name, [string]$test, [string]$chan, [string]$mutated) {
  if ($mutated -eq $null) { return }
  $d = Join-Path $work ($name -replace '[^A-Za-z0-9]+', '-')
  New-Item -ItemType Directory -Force $d | Out-Null
  [IO.File]::WriteAllText((Join-Path $d 'IPbind.cs'), $mutated)
  Copy-Item (Join-Path $root "Version-$chan-test.cs") $d
  Copy-Item (Join-Path $root ".github\test\$test.cs") $d
  $exe = Join-Path $d 'mutant.exe'
  $null = & $csc /nologo /target:exe "/out:$exe" "/main:IPbindTest.$test" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Windows.Forms.dll `
    (Join-Path $d 'IPbind.cs') (Join-Path $d "Version-$chan-test.cs") (Join-Path $d "$test.cs") 2>&1
  if ($LASTEXITCODE -ne 0) { Write-Host "ERROR mutant '$name' did not compile"; $script:bad++; return }
  Push-Location $d
  try { $null = & $exe 2>&1; $code = $LASTEXITCODE } finally { Pop-Location }
  if ($code -ne 0) { Write-Host "PASS mutant killed: $name ($test $chan exit $code)" }
  else { Write-Host "FAIL mutant survived: $name ($test $chan passed on bad code)"; $script:bad++ }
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

# 3. UninstallerRefreshGateTest: the failure marker never read (L3).
$m3 = Mutate $src 'if (File.Exists(failedFile)' 'if (false && File.Exists(failedFile)' 'marker-ignored'
Expect-Killed 'refresh failure marker ignored' 'UninstallerRefreshGateTest' 'beta' $m3

# 4. UpdatePingSkipTest: the env check removed (2.3.155).
$m4 = Mutate $src 'get { return Environment.GetEnvironmentVariable("IPBIND_SKIP_UPDATE_PING") == "1"; }' 'get { return false; }' 'skip-removed'
foreach ($c in 'beta', 'prod') { Expect-Killed 'ping skip removed' 'UpdatePingSkipTest' $c $m4 }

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
  Guard-Case 'About adds state to prod line' (Mutate $src 'It counts only the country the request came from' 'It counts only the country and state the request came from' 'about-state') $null $false
  Guard-Case 'prod About uses the Beta line' (Mutate $src 'return PrivacyLine1 + "\r\n" + (isBeta ? PrivacyLine2Beta : PrivacyLine2);' 'return PrivacyLine1 + "\r\n" + PrivacyLine2Beta;' 'about-beta') $null $false
  Guard-Case 'privacy.txt mentions province' $src { param($d) $p = Join-Path $d 'installer\privacy.txt'; [IO.File]::WriteAllText($p, ([IO.File]::ReadAllText($p) -replace 'keeps only the country\.', 'keeps only the country and province.')) } $false
  Guard-Case 'privacy.txt one word changed' $src { param($d) $p = Join-Path $d 'installer\privacy.txt'; [IO.File]::WriteAllText($p, ([IO.File]::ReadAllText($p) -replace 'rough usage', 'usage')) } $false
  Guard-Case 'prod installer shows privacy-beta.txt' $src { param($d) $p = Join-Path $d 'installer\IPbind.iss'; $t = [IO.File]::ReadAllText($p); [IO.File]::WriteAllText($p, ($t -replace '(?m)^InfoBeforeFile=privacy\.txt', 'InfoBeforeFile=privacy-beta.txt')) } $false
}

for ($i = 0; $i -lt 10; $i++) { try { Remove-Item -Recurse -Force $work -ErrorAction Stop; break } catch { Start-Sleep -Milliseconds 500 } }
if ($script:bad -gt 0) { Write-Host "MUTATION CHECKS: FAIL ($script:bad)"; exit 1 }
Write-Host 'MUTATION CHECKS: PASS'
exit 0
