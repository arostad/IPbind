# 2.3.165 (RC pass list item 3): the app tells the user why the last update failed.
# The update helper writes update-error.txt next to the exe and relaunches it.
# This plants that file next to a scratch copy of the built exe, starts the real
# app and requires:
#   - the "<app> - Update failed" dialog appears, with the details from the file;
#   - update-error.txt is gone (it is deleted before the dialog opens);
#   - after OK, no second notice appears and the main window is there;
#   - a second launch shows no notice (once only).
# The settings folder must already have dhcp-reminder-dismissed.txt (the UI suite
# prepare step writes it), so the Return-to-DHCP reminder does not come first.
# Must run elevated (the app is elevated; UIPI blocks clicks from a lower level).
# Not elevated is a FAIL (exit 2), never a skip.
param(
  [Parameter(Mandatory = $true)][string]$ExePath,
  [string]$Out = ''
)
$ErrorActionPreference = 'Stop'
$env:IPBIND_SKIP_UPDATE_PING = '1'
if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { Write-Host 'FAIL: setup: not elevated; this test must run elevated (it never skips)'; Write-Host 'UPDATE-ERROR NOTICE: FAIL (not elevated)'; exit 2 }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class UenW {
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
  public struct RECT { public int L, T, R, B; }
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  // Every visible top-level window title. The notice is OWNED by the main
  // window, and UI Automation lists owned windows under their owner, not under
  // the desktop root, so a root-children search never sees it.
  public static System.Collections.Generic.List<IntPtr> Visible() {
    var list = new System.Collections.Generic.List<IntPtr>();
    EnumWindows((h, l) => { if (IsWindowVisible(h)) list.Add(h); return true; }, IntPtr.Zero);
    return list;
  }
  public static string Title(IntPtr h) { var sb = new System.Text.StringBuilder(512); GetWindowText(h, sb, 512); return sb.ToString(); }
}
'@
[UenW]::SetThreadDpiAwarenessContext([IntPtr](-4)) | Out-Null
. (Join-Path $PSScriptRoot 'TestScratch.ps1')
$work = New-IPbindScratchDir -Name 'update-error-notice'
if (-not $Out) { $Out = $work }
New-Item -ItemType Directory -Force $Out | Out-Null
$log = Join-Path $Out 'update-error-notice.txt'
$script:failures = @()
function L([string]$s) { $line = "[$((Get-Date).ToString('HH:mm:ss.fff'))] $s"; Write-Host $line; Add-Content -Path $log -Value $line }
function Check([bool]$ok, [string]$what) { if ($ok) { L "PASS: $what" } else { L "FAIL: $what"; $script:failures += $what } }
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$True_ = [System.Windows.Automation.Condition]::TrueCondition
function FindWin([string]$like, [int]$sec) {
  $end = (Get-Date).AddSeconds($sec)
  do {
    foreach ($h in [UenW]::Visible()) { if ([UenW]::Title($h) -like $like) { return $AE::FromHandle($h) } }
    Start-Sleep -Milliseconds 250
  } while ((Get-Date) -lt $end)
  return $null
}
function CountWin([string]$like) { @([UenW]::Visible() | Where-Object { [UenW]::Title($_) -like $like }).Count }
function Texts($win) { ($win.FindAll($TS::Descendants, $True_) | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join ' | ' }
function Shot($win, [string]$name) {
  try {
    $r = New-Object UenW+RECT; [UenW]::GetWindowRect([IntPtr]$win.Current.NativeWindowHandle, [ref]$r) | Out-Null
    $bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size)
    $bmp.Save((Join-Path $Out "$name.png")); $g.Dispose(); $bmp.Dispose(); L "shot $name"
  } catch { L "shot $name failed: $($_.Exception.Message)" }
}
function ClickOk($win) {
  foreach ($b in $win.FindAll($TS::Descendants, $True_)) {
    # WinForms buttons here show up as panes, so match the BUTTON window class too.
    if ($b.Current.Name -eq 'OK' -and ($b.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' -or $b.Current.ClassName -like 'WindowsForms10.BUTTON*')) {
      # WPF buttons have no HWND, so BM_CLICK cannot reach them; use the UIA Invoke pattern first.
      $inv = $null
      if ($b.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$inv)) { $inv.Invoke(); return $true }
      $hwnd = [IntPtr]$b.Current.NativeWindowHandle
      if ($hwnd -ne [IntPtr]::Zero) { [UenW]::PostMessage($hwnd, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; return $true }
    }
  }
  return $false
}
function Stop-Copy([string]$exe) {
  Get-Process -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -eq $exe } catch { $false } } | ForEach-Object {
    try { $_.CloseMainWindow() | Out-Null } catch {}
    if (-not $_.WaitForExit(5000)) { Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }
  }
}

$src = (Resolve-Path $ExePath).Path
$pv = (Get-Item $src).VersionInfo.ProductVersion
$app = if ($pv -like '*b') { 'IPbind Beta' } else { 'IPbind' }
$exe = Join-Path $work 'IPbind-notice-test.exe'
Copy-Item $src $exe
$errFile = Join-Path $work 'update-error.txt'
$details = 'The installer exited with code 5.'
Set-Content -LiteralPath $errFile -Value ("Update failed: " + $details) -NoNewline
L "exe $src ($pv) copied to $exe; planted $errFile"
# D2: a copy under scratch is a portable copy (no unins000.exe beside it), so its
# settings live in <exename>.settings.ini beside the exe, not in %APPDATA%.
# Seed the reminder dismissal there, the same way the suite seeds AppData for an
# installed copy, so the Return-to-DHCP reminder does not come before the notice.
$portableIni = Join-Path $work ([IO.Path]::GetFileNameWithoutExtension($exe) + '.settings.ini')
$installedCopy = Test-Path (Join-Path $work 'unins000.exe')
if (-not $installedCopy) {
  Set-Content -LiteralPath $portableIni -Value "; IPbind portable settings`r`n[dhcp-reminder-dismissed.txt]`r`ntest`r`n[update-check.txt]`r`nmanual`r`n"
  L "portable copy: seeded $portableIni with dhcp-reminder-dismissed.txt"
}
$settings = Join-Path $env:APPDATA $app
if (-not (Test-Path (Join-Path $settings 'dhcp-reminder-dismissed.txt'))) { L "FAIL: setup: $settings\dhcp-reminder-dismissed.txt is missing (the reminder would come first)"; exit 2 }
try {
  # ---- launch 1: notice once
  Start-Process $exe | Out-Null
  $dlg = FindWin "$app - Update failed" 30
  Check ($null -ne $dlg) "launch 1: the '$app - Update failed' dialog appeared"
  if ($dlg) {
    Start-Sleep -Milliseconds 800
    Check ((CountWin "$app - Update failed") -eq 1) 'launch 1: exactly one notice window'
    Shot $dlg 'update-failed-notice'
    $t = Texts $dlg
    L "dialog texts: $t"
    Check ($t -like "*couldn$([char]0x2019)t install the update, so your current version was kept.*") 'launch 1: the dialog says the update failed and the current version was kept'
    Check ($t -like "*Details: $details*") 'launch 1: the dialog shows the details from update-error.txt'
    Check (-not (Test-Path -LiteralPath $errFile)) 'launch 1: update-error.txt was deleted'
    Check (ClickOk $dlg) 'launch 1: OK clicked'
    Start-Sleep -Seconds 2
    Check ($null -eq (FindWin "$app - Update failed" 3)) 'launch 1: the notice closed and did not open again'
  }
  Check ($null -ne (FindWin "$app v*" 15)) 'launch 1: the main window is open'
  Check (-not (Test-Path -LiteralPath $errFile)) 'after launch 1: update-error.txt is gone'
  Stop-Copy $exe
  Start-Sleep -Seconds 1
  # ---- launch 2: no notice
  Start-Process $exe | Out-Null
  $main = FindWin "$app v*" 30
  Check ($null -ne $main) 'launch 2: the main window is open'
  Start-Sleep -Seconds 4
  Check ($null -eq (FindWin "$app - Update failed" 1)) 'launch 2: no update-failed notice (shown once only)'
} finally {
  Stop-Copy $exe
}
if ($script:failures.Count -gt 0) { L "UPDATE-ERROR NOTICE: FAIL ($($script:failures.Count))"; exit 1 }
L 'UPDATE-ERROR NOTICE: PASS'
exit 0
