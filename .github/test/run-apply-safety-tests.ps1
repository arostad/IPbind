$ErrorActionPreference = 'Stop'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
powershell -NoProfile -File (Join-Path $PSScriptRoot 'check-test-scratch.ps1')
if ($LASTEXITCODE -ne 0) { throw 'test scratch guard failed' }
# 2.3.159 (gilfoyle N5): the update-test verdict reads a pass as a pass and every real
# failure marker as a fail.
powershell -NoProfile -File (Join-Path $PSScriptRoot 'check-update-verdict.ps1')
if ($LASTEXITCODE -ne 0) { throw 'update verdict check failed' }
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }
if (-not (Test-Path .\Version.cs)) {
  powershell -ExecutionPolicy Bypass -File .\Build-Exe.ps1 -Channel beta
}
$src = Get-Content -Raw .\IPbind.cs
# MainForm is a non-public class; the test lives in another namespace in the same assembly.
$cargs = @(
  '/nologo', '/target:exe', '/out:apply-safety-tests.exe',
  '/main:IPbindTest.ApplySafetyTest',
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
  '/r:System.Net.Http.dll', '/r:System.Windows.Forms.dll',
  'IPbind.cs', 'Version.cs', '.github\test\ApplySafetyTest.cs', '.github\test\TestScratch.cs'
)
& $csc @cargs
if ($LASTEXITCODE -ne 0) { throw 'Apply safety test compile failed' }
& .\apply-safety-tests.exe
if ($LASTEXITCODE -ne 0) { throw 'Apply safety tests failed' }

$displayArgs = @(
  '/nologo', '/target:exe', '/out:adapter-display-tests.exe',
  '/main:IPbindTest.AdapterDisplayTest',
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
  '/r:System.Net.Http.dll', '/r:System.Windows.Forms.dll',
  'IPbind.cs', 'Version.cs', '.github\test\AdapterDisplayTest.cs', '.github\test\TestScratch.cs'
)
& $csc @displayArgs
if ($LASTEXITCODE -ne 0) { throw 'Adapter display test compile failed' }
& .\adapter-display-tests.exe
if ($LASTEXITCODE -ne 0) { throw 'Adapter display tests failed' }

# 2.3.144: Save List sorts the IP list numerically; defaults ship sorted; load does not sort.
$sortArgs = @(
  '/nologo', '/warnaserror+', '/target:exe', '/out:ip-list-sort-tests.exe',
  '/main:IPbindTest.IpListSortTest',
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
  '/r:System.Net.Http.dll', '/r:System.Windows.Forms.dll',
  'IPbind.cs', 'Version.cs', '.github\test\IpListSortTest.cs', '.github\test\TestScratch.cs'
)
& $csc @sortArgs
if ($LASTEXITCODE -ne 0) { throw 'IP list sort test compile failed' }
& .\ip-list-sort-tests.exe
if ($LASTEXITCODE -ne 0) { throw 'IP list sort tests failed' }

# 2.3.144: console colors only the OK / WARN / ERR / INFO tags (real console control + LogConsole).
$colorArgs = @(
  '/nologo', '/warnaserror+', '/target:exe', '/out:console-color-tests.exe',
  '/main:IPbindTest.ConsoleColorTest',
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
  '/r:System.Net.Http.dll', '/r:System.Windows.Forms.dll',
  'IPbind.cs', 'Version.cs', '.github\test\ConsoleColorTest.cs', '.github\test\TestScratch.cs'
)
& $csc @colorArgs
if ($LASTEXITCODE -ne 0) { throw 'Console color test compile failed' }
& .\console-color-tests.exe
if ($LASTEXITCODE -ne 0) { throw 'Console color tests failed' }

# 2.3.163 (security item 9): the update helper only takes updater-made files and only a
# file validly signed by Andrew Rostad (tampered pending with a matching hash is refused).
$hhArgs = @(
  '/nologo', '/warnaserror+', '/target:exe', '/out:update-helper-hardening-tests.exe',
  '/main:IPbindTest.UpdateHelperHardeningTest',
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
  '/r:System.Net.Http.dll', '/r:System.Windows.Forms.dll',
  'IPbind.cs', 'Version.cs', '.github\test\UpdateHelperHardeningTest.cs', '.github\test\TestScratch.cs'
)
& $csc @hhArgs
if ($LASTEXITCODE -ne 0) { throw 'Update helper hardening test compile failed' }
& .\update-helper-hardening-tests.exe
if ($LASTEXITCODE -ne 0) { throw 'Update helper hardening tests failed' }
# Prod-channel compile of the same sources: DebugLog must create no files or folders.
$prodVer = @'
using System.Reflection;
[assembly: AssemblyTitle("IPbind")]
[assembly: AssemblyProduct("IPbind")]
[assembly: AssemblyVersion("2.3.139")]
[assembly: AssemblyFileVersion("2.3.139")]
[assembly: AssemblyInformationalVersion("2.3.139")]
namespace IPbind
{
    internal static class BuildInfo
    {
        public const string Version = "2.3.139";
        public const string Channel = "prod";
        public static readonly bool IsBeta = Channel == "beta";
        public static readonly string DisplayVersion = IsBeta ? Version + "b" : Version;
        public const string AppName = "IPbind";
        public const string ReleaseTag = "latest";
    }
}
'@
Set-Content -Path .\Version-prod-test.cs -Value $prodVer -Encoding UTF8
$logArgs = @(
  '/nologo', '/warnaserror+', '/target:exe', '/out:debug-log-prod-tests.exe',
  '/main:IPbindTest.DebugLogTest',
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
  '/r:System.Net.Http.dll', '/r:System.Windows.Forms.dll',
  'IPbind.cs', 'Version-prod-test.cs', '.github\test\DebugLogTest.cs', '.github\test\TestScratch.cs'
)
& $csc @logArgs
if ($LASTEXITCODE -ne 0) { throw 'Prod debug-log test compile failed' }
& .\debug-log-prod-tests.exe
if ($LASTEXITCODE -ne 0) { throw 'Prod debug-log test failed' }

# Beta-channel compile: coalesced INFO writes, immediate ERROR/Stop flush.
# Do not reuse a pre-existing Version.cs — the Build workflow may have
# written a prod one earlier in the same job.
$betaVer = @'
using System.Reflection;
[assembly: AssemblyTitle("IPbind Beta")]
[assembly: AssemblyProduct("IPbind Beta")]
[assembly: AssemblyVersion("2.3.140")]
[assembly: AssemblyFileVersion("2.3.140")]
[assembly: AssemblyInformationalVersion("2.3.140b")]
namespace IPbind
{
    internal static class BuildInfo
    {
        public const string Version = "2.3.140";
        public const string Channel = "beta";
        public static readonly bool IsBeta = Channel == "beta";
        public static readonly string DisplayVersion = IsBeta ? Version + "b" : Version;
        public const string AppName = "IPbind Beta";
        public const string ReleaseTag = "beta";
    }
}
'@
Set-Content -Path .\Version-beta-test.cs -Value $betaVer -Encoding UTF8
$logBetaArgs = @(
  '/nologo', '/warnaserror+', '/target:exe', '/out:debug-log-batch-tests.exe',
  '/main:IPbindTest.DebugLogBatchTest',
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
  '/r:System.Net.Http.dll', '/r:System.Windows.Forms.dll',
  'IPbind.cs', 'Version-beta-test.cs', '.github\test\DebugLogBatchTest.cs', '.github\test\TestScratch.cs'
)
& $csc @logBetaArgs
if ($LASTEXITCODE -ne 0) { throw 'Beta debug-log batch test compile failed' }
& .\debug-log-batch-tests.exe
if ($LASTEXITCODE -ne 0) { throw 'Beta debug-log batch test failed' }

# 128 -> current in-app update must refresh the uninstaller (unit checks).
$upgradeArgs = @(
  '/nologo', '/warnaserror+', '/target:exe', '/out:upgrade-uninstaller-tests.exe',
  '/main:IPbindTest.UpgradeUninstallerTest',
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
  '/r:System.Net.Http.dll', '/r:System.Windows.Forms.dll',
  'IPbind.cs', 'Version.cs', '.github\test\UpgradeUninstallerTest.cs', '.github\test\TestScratch.cs'
)
if (-not (Test-Path .\Version.cs)) {
  powershell -ExecutionPolicy Bypass -File .\Build-Exe.ps1
}
& $csc @upgradeArgs
if ($LASTEXITCODE -ne 0) { throw 'Upgrade-uninstaller unit test compile failed' }
& .\upgrade-uninstaller-tests.exe
if ($LASTEXITCODE -ne 0) { throw 'Upgrade-uninstaller unit tests failed' }

# 2.3.148: title bars use each window's BackColor (active and inactive); the
# Before you start dialog has its own title; Apply uses exactly the textbox and
# Keep DHCP removes leftover default-list addresses that no record covers.
# 2.3.149: remembered adapter survives a USB port change and is never silently swapped.
# 2.3.161: Apply / Return to DHCP against a fake adapter: the Keep DHCP record always
# matches what IPbind added, DNS registration is restored, a stale record gives no
# netsh errors, and the inside-DHCP-network / in-use paths (simulated lease and ARP).
# 2.3.167: Settings window + portable settings ini.
foreach ($t in 'TitleBarTest', 'ApplyListTest', 'AdapterMemoryTest', 'ApplyRecordTest', 'SettingsStoreTest') {
  $out = "$($t.ToLower())s.exe"
  & $csc /nologo /warnaserror+ /target:exe "/out:$out" "/main:IPbindTest.$t" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Windows.Forms.dll `
    IPbind.cs Version.cs ".github\test\$t.cs" .github\test\TestScratch.cs
  if ($LASTEXITCODE -ne 0) { throw "$t compile failed" }
  & ".\$out"
  if ($LASTEXITCODE -ne 0) { throw "$t failed" }
}

# 2.3.153: the installer-update helper restarts the installed exe of its own
# channel ("IPbind Beta.exe" for the Beta, "IPbind.exe" for prod).
foreach ($pair in @(@('beta', '.\Version-beta-test.cs'), @('prod', '.\Version-prod-test.cs'))) {
  $out = "relaunch-$($pair[0])-tests.exe"
  & $csc /nologo /warnaserror+ /target:exe "/out:$out" /main:IPbindTest.RelaunchTest `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Windows.Forms.dll `
    IPbind.cs $pair[1] .github\test\RelaunchTest.cs .github\test\TestScratch.cs
  if ($LASTEXITCODE -ne 0) { throw "RelaunchTest ($($pair[0])) compile failed" }
  & ".\$out"
  if ($LASTEXITCODE -ne 0) { throw "RelaunchTest ($($pair[0])) failed" }
}

# 2.3.154: a failed first-launch uninstaller-refresh download must not crash
# startup (SetCompatibleTextRenderingDefault ran after the refresh window).
foreach ($pair in @(@('beta', '.\Version-beta-test.cs'), @('prod', '.\Version-prod-test.cs'))) {
  $out = "refresh-crash-$($pair[0])-tests.exe"
  & $csc /nologo /warnaserror+ /target:exe "/out:$out" /main:IPbindTest.RefreshCrashTest `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Windows.Forms.dll `
    IPbind.cs $pair[1] .github\test\RefreshCrashTest.cs .github\test\TestScratch.cs
  if ($LASTEXITCODE -ne 0) { throw "RefreshCrashTest ($($pair[0])) compile failed" }
  & ".\$out"
  if ($LASTEXITCODE -ne 0) { throw "RefreshCrashTest ($($pair[0])) failed" }
}

# 2.3.156: the first-launch uninstaller refresh obeys update-check.txt ("manual"
# means no download). 2.3.157: only an HTTP 404 stops retries for a version;
# transient failures are retried at a later launch (backoff 1 hour), both channels.
foreach ($pair in @(@('beta', '.\Version-beta-test.cs'), @('prod', '.\Version-prod-test.cs'))) {
  $out = "refresh-gate-$($pair[0])-tests.exe"
  & $csc /nologo /warnaserror+ /target:exe "/out:$out" /main:IPbindTest.UninstallerRefreshGateTest `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Windows.Forms.dll `
    IPbind.cs $pair[1] .github\test\UninstallerRefreshGateTest.cs .github\test\TestScratch.cs
  if ($LASTEXITCODE -ne 0) { throw "UninstallerRefreshGateTest ($($pair[0])) compile failed" }
  & ".\$out"
  if ($LASTEXITCODE -ne 0) { throw "UninstallerRefreshGateTest ($($pair[0])) failed" }
}

# 2.3.155: IPBIND_SKIP_UPDATE_PING=1 makes the update check skip the ping Worker
# (CI and test launches must not count as usage); unset, it still pings.
foreach ($pair in @(@('beta', '.\Version-beta-test.cs'), @('prod', '.\Version-prod-test.cs'))) {
  $out = "update-ping-skip-$($pair[0])-tests.exe"
  & $csc /nologo /warnaserror+ /target:exe "/out:$out" /main:IPbindTest.UpdatePingSkipTest `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Windows.Forms.dll `
    IPbind.cs $pair[1] .github\test\UpdatePingSkipTest.cs .github\test\TestScratch.cs
  if ($LASTEXITCODE -ne 0) { throw "UpdatePingSkipTest ($($pair[0])) compile failed" }
  & ".\$out"
  if ($LASTEXITCODE -ne 0) { throw "UpdatePingSkipTest ($($pair[0])) failed" }
}

# 2.3.163 (security item 8): netsh and ipconfig only by full System32 path.
$srcText = Get-Content -Raw .\IPbind.cs
$bare = [regex]::Matches($srcText, '(RunProc|ProcessStartInfo|Process\.Start)\(\s*"(netsh|ipconfig)(\.exe)?"')
if ($bare.Count -gt 0) { throw "IPbind.cs starts netsh/ipconfig by bare name: $(($bare | ForEach-Object { $_.Value }) -join ', ')" }
Write-Host 'PASS netsh/ipconfig are started by full System32 path'

# 2.3.167b (Standards v0.1.64 / gilfoyle H1): UIA tests must not use global input APIs.
& (Join-Path $PSScriptRoot 'check-no-global-input.ps1')
if ($LASTEXITCODE -ne 0) { throw 'check-no-global-input.ps1 failed' }
