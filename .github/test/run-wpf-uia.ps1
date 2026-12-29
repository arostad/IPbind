# Automated WPF UI Automation + real Test-LAN verification suite for IPbind Beta (2.3.167b+).
# Runs cleanly both locally on MateBookX and in CI (pass -SkipTestLan in CI).
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$TestAdapter = 'Test-LAN',
    [switch]$SkipTestLan,
    [switch]$CrossDpiOnly,
    [string]$DragShotPrefix = 'realdrag-after-'
)

$ErrorActionPreference = 'Stop'
$env:IPBIND_SKIP_UPDATE_PING = '1'

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -ReferencedAssemblies UIAutomationClient, UIAutomationTypes, WindowsBase @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Automation;

public static class WpfUiaNative {
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, string lParam);
    public static void SetWinText(IntPtr hWnd, string text) { SendMessage(hWnd, 0x000C, IntPtr.Zero, text); }
    public struct RECT { public int L, T, R, B; }

    public static void InvokeAsync(InvokePattern p) { Task.Run(() => { try { p.Invoke(); } catch { } }); }
    public static void ToggleAsync(TogglePattern p) { Task.Run(() => { try { p.Toggle(); } catch { } }); }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }
    public delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr data);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFOEX mi);
    [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr data);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr hmon, int dpiType, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);

    public static List<string> ListMonitors() {
        var list = new List<string>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr h, IntPtr hdc, ref RECT r, IntPtr d) {
            MONITORINFOEX mi = new MONITORINFOEX();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
            GetMonitorInfo(h, ref mi);
            uint dx = 96, dy = 96;
            GetDpiForMonitor(h, 0, out dx, out dy);
            bool primary = (mi.dwFlags & 1) != 0;
            list.Add(mi.szDevice + "|" + (primary ? "1" : "0") + "|" + dx + "|" +
                mi.rcWork.L + "|" + mi.rcWork.T + "|" + mi.rcWork.R + "|" + mi.rcWork.B + "|" +
                mi.rcMonitor.L + "|" + mi.rcMonitor.T + "|" + mi.rcMonitor.R + "|" + mi.rcMonitor.B);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static string WindowMetrics(IntPtr h) {
        RECT r; GetWindowRect(h, out r);
        uint dpi = GetDpiForWindow(h);
        IntPtr m = MonitorFromWindow(h, 2);
        MONITORINFOEX mi = new MONITORINFOEX();
        mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
        GetMonitorInfo(m, ref mi);
        int pw = r.R - r.L, ph = r.B - r.T;
        double scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        return mi.szDevice + "|" + dpi + "|" + r.L + "|" + r.T + "|" + pw + "|" + ph + "|" +
            Math.Round(pw / scale, 1).ToString(ci) + "|" + Math.Round(ph / scale, 1).ToString(ci) + "|" +
            (IsZoomed(h) ? "1" : "0");
    }

    // Live UIA layout audit: walks visible descendants and checks that no control clips outside the
    // window frame (respecting vertically scrollable containers for vertical overflow while still
    // catching horizontal clipping everywhere and vertical clipping on all non-scrolling content).
    public static List<string> LiveLayoutAudit(IntPtr h) {
        var bad = new List<string>();
        RECT wr; GetWindowRect(h, out wr);
        var root = AutomationElement.FromHandle(h);
        int checkedCount = 0;
        WalkAudit(root, wr, false, ref checkedCount, bad);
        bad.Insert(0, "checked=" + checkedCount + " issues=" + bad.Count);
        return bad;
    }

    private static void WalkAudit(AutomationElement node, RECT wr, bool inVScroll, ref int checkedCount, List<string> bad) {
        var walker = TreeWalker.ControlViewWalker;
        AutomationElement child = null;
        try { child = walker.GetFirstChild(node); } catch { return; }
        while (child != null) {
            bool childVScroll = inVScroll;
            try {
                if (!child.Current.IsOffscreen) {
                    object spObj;
                    if (!childVScroll && child.TryGetCurrentPattern(ScrollPattern.Pattern, out spObj)) {
                        var sp = (ScrollPattern)spObj;
                        if (sp.Current.VerticallyScrollable) childVScroll = true;
                    }
                    var b = child.Current.BoundingRectangle;
                    if (!b.IsEmpty && b.Width > 0 && b.Height > 0) {
                        checkedCount++;
                        double tol = 3.0;
                        bool hBad = (b.Left < wr.L - tol || b.Right > wr.R + tol);
                        bool vBad = !inVScroll && (b.Top < wr.T - tol || b.Bottom > wr.B + tol);
                        if (hBad || vBad) {
                            bad.Add((child.Current.AutomationId ?? "") + "|" + (child.Current.Name ?? "") +
                                " bounds=" + (int)b.Left + "," + (int)b.Top + "," + (int)b.Right + "," + (int)b.Bottom +
                                " win=" + wr.L + "," + wr.T + "," + wr.R + "," + wr.B);
                        }
                    }
                }
                WalkAudit(child, wr, childVScroll, ref checkedCount, bad);
            } catch { }
            try { child = walker.GetNextSibling(child); } catch { break; }
        }
    }

    public static List<string> ListProcessWindows(int targetPid) {
        var list = new List<string>();
        EnumWindows((h, l) => {
            if (!IsWindowVisible(h)) return true;
            uint pid; GetWindowThreadProcessId(h, out pid);
            if ((int)pid != targetPid) return true;
            var sb = new StringBuilder(512);
            GetWindowText(h, sb, sb.Capacity);
            string title = sb.ToString();
            if (!string.IsNullOrEmpty(title)) list.Add(h.ToInt64() + "|" + title);
            return true;
        }, IntPtr.Zero);
        return list;
    }
}
'@
[WpfUiaNative]::SetThreadDpiAwarenessContext([IntPtr](-4)) | Out-Null

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$logPath = Join-Path $OutDir 'uia-log.txt'
$donePath = Join-Path $OutDir 'uia.done'
if (Test-Path $logPath) { Remove-Item $logPath -Force }
if (Test-Path $donePath) { Remove-Item $donePath -Force }

$script:passed = 0
$script:failed = 0

function Log([string]$msg) {
    $line = "[$((Get-Date).ToString('HH:mm:ss'))] $msg"
    Add-Content -Path $logPath -Value $line -Encoding UTF8
    Write-Host $line
}
function Check([bool]$ok, [string]$what) {
    if ($ok) { $script:passed++; Log "PASS $what" }
    else { $script:failed++; Log "FAIL $what" }
}

$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]

# Win32 EnumWindows finder: finds ANY visible top-level or owned modal window for $proc.Id
# in milliseconds without walking a blocked owner's UIA subtree (zero COM deadlock).
function FindProcWindow([int]$targetPid, [string]$pattern, [int]$timeoutSec = 12) {
    $end = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $end) {
        $wins = [WpfUiaNative]::ListProcessWindows($targetPid)
        foreach ($entry in $wins) {
            $parts = $entry.Split('|', 2)
            if ($parts.Length -eq 2 -and ($parts[1] -like $pattern)) {
                $hwnd = [IntPtr][long]$parts[0]
                try {
                    $el = $AE::FromHandle($hwnd)
                    if ($el -ne $null) { return $el }
                } catch { }
            }
        }
        Start-Sleep -Milliseconds 120
    }
    return $null
}

function FindById($root, [string]$id, [int]$timeoutSec = 8) {
    if ($root -eq $null) { return $null }
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id)
    $end = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $end) {
        try {
            $el = $root.FindFirst($TS::Descendants, $cond)
            if ($el -ne $null) { return $el }
        } catch { }
        Start-Sleep -Milliseconds 120
    }
    return $null
}

function InvokeEl($el) {
    $pat = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pat.Invoke()
}
function InvokeAsync($el) {
    $pat = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    [WpfUiaNative]::InvokeAsync($pat)
}
function ToggleEl($el, [bool]$wantOn) {
    $pat = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $isOn = ($pat.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On)
    if ($isOn -ne $wantOn) { $pat.Toggle() }
}
function ToggleAsync($el) {
    $pat = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    [WpfUiaNative]::ToggleAsync($pat)
}
function SetVal($el, [string]$val) {
    $pat = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $pat.SetValue($val)
}

function ShotWindow($win, [string]$fileName) {
    try {
        $h = [IntPtr]$win.Current.NativeWindowHandle
        [WpfUiaNative]::SetForegroundWindow($h) | Out-Null
        Start-Sleep -Milliseconds 250
        $r = New-Object WpfUiaNative+RECT
        [WpfUiaNative]::GetWindowRect($h, [ref]$r) | Out-Null
        $w = [Math]::Max(1, $r.R - $r.L)
        $hh = [Math]::Max(1, $r.B - $r.T)
        $bmp = New-Object System.Drawing.Bitmap $w, $hh
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size $w, $hh))
        $g.Dispose()
        $outPath = Join-Path $OutDir $fileName
        $bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        Log "SHOT $fileName ($($w)x$($hh))"
    } catch {
        Log "WARN ShotWindow $fileName failed: $($_.Exception.Message)"
    }
}


function Get-DifferentDpiMonitors {
    $raw = [WpfUiaNative]::ListMonitors()
    $mons = @()
    foreach ($line in $raw) {
        $p = $line.Split('|')
        $mons += [pscustomobject]@{
            Device = $p[0]; Primary = ($p[1] -eq '1'); Dpi = [int]$p[2]
            WorkL = [int]$p[3]; WorkT = [int]$p[4]; WorkR = [int]$p[5]; WorkB = [int]$p[6]
            MonL = [int]$p[7]; MonT = [int]$p[8]; MonR = [int]$p[9]; MonB = [int]$p[10]
        }
    }
    if ($mons.Count -lt 2) { return $null }
    $m1 = $mons | Where-Object { $_.Primary } | Select-Object -First 1
    if ($m1 -eq $null) { $m1 = $mons[0] }
    $m2 = $mons | Where-Object { $_.Device -ne $m1.Device -and $_.Dpi -ne $m1.Dpi } | Select-Object -First 1
    if ($m2 -eq $null) { return $null }
    return ,@($m1, $m2)
}

function Get-WinMetrics([IntPtr]$h) {
    $p = ([WpfUiaNative]::WindowMetrics($h)).Split('|')
    [pscustomobject]@{
        Mon = $p[0]; Dpi = [int]$p[1]
        X = [int]$p[2]; Y = [int]$p[3]; PW = [int]$p[4]; PH = [int]$p[5]
        DipW = [double]::Parse($p[6], [Globalization.CultureInfo]::InvariantCulture)
        DipH = [double]::Parse($p[7], [Globalization.CultureInfo]::InvariantCulture)
        Zoomed = ($p[8] -eq '1')
    }
}

function Move-WinSwp([IntPtr]$h, [int]$x, [int]$y) {
    [WpfUiaNative]::SetWindowPos($h, [IntPtr]::Zero, $x, $y, 0, 0, 0x0015) | Out-Null
    Start-Sleep -Milliseconds 500
}

function Drag-WinToMonitor([IntPtr]$h, $targetMon) {
    # Re-read current rect & DPI before grabbing so grab point stays accurate even if window resized.
    $m = Get-WinMetrics $h
    [WpfUiaNative]::SetForegroundWindow($h) | Out-Null
    Start-Sleep -Milliseconds 180
    $grabX = $m.X + [int]($m.PW * 0.35)
    $grabY = $m.Y + [int](16 * $m.Dpi / 96.0)
    # Aim cursor near the center-top of target monitor work area so window lands fully on-screen.
    $tw = $targetMon.WorkR - $targetMon.WorkL
    $th = $targetMon.WorkB - $targetMon.WorkT
    $destX = $targetMon.WorkL + [int]($tw * 0.45)
    $destY = $targetMon.WorkT + [int]([Math]::Min(160, $th * 0.18))
    [WpfUiaNative]::SetCursorPos($grabX, $grabY) | Out-Null
    Start-Sleep -Milliseconds 120
    [WpfUiaNative]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 120
    $steps = 28
    for ($i = 1; $i -le $steps; $i++) {
        $nx = [int]($grabX + ($destX - $grabX) * $i / $steps)
        $ny = [int]($grabY + ($destY - $grabY) * $i / $steps)
        [WpfUiaNative]::SetCursorPos($nx, $ny) | Out-Null
        Start-Sleep -Milliseconds 20
    }
    Start-Sleep -Milliseconds 120
    [WpfUiaNative]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 650
}

function Test-WindowCrossDpi([string]$label, $winEl, $m1, $m2, [string]$shotKey, [bool]$testMaxRestore = $false) {
    $h = [IntPtr]$winEl.Current.NativeWindowHandle
    $m1x = $m1.WorkL + 160; $m1y = $m1.WorkT + 100
    $m2x = $m2.WorkL + 120; $m2y = $m2.WorkT + 80
    Move-WinSwp $h $m1x $m1y
    $base = Get-WinMetrics $h
    $audit0 = [WpfUiaNative]::LiveLayoutAudit($h)
    Log "DPI [$label] start $($base.Mon) dpi=$($base.Dpi) $($base.PW)x$($base.PH)px dip=$($base.DipW)x$($base.DipH) $($audit0[0])"
    Check ($base.Dpi -eq $m1.Dpi) "CrossDPI [$label] start DPI matches $($m1.Device) ($($base.Dpi) == $($m1.Dpi))"
    Check ($audit0.Count -eq 1) "CrossDPI [$label] start live layout audit clean ($($audit0[0]))"
    ShotWindow $winEl "$($DragShotPrefix)$($shotKey)-d1-start.png"

    # 1. SetWindowPos -> m2
    Move-WinSwp $h $m2x $m2y
    $s2 = Get-WinMetrics $h
    $a2 = [WpfUiaNative]::LiveLayoutAudit($h)
    $dw = [Math]::Abs($s2.DipW - $base.DipW); $dh = [Math]::Abs($s2.DipH - $base.DipH)
    Log "DPI [$label] SWP->D2 $($s2.Mon) dpi=$($s2.Dpi) $($s2.PW)x$($s2.PH)px dip=$($s2.DipW)x$($s2.DipH) dDip=$([Math]::Round($dw,1)),$([Math]::Round($dh,1)) $($a2[0])"
    Check ($s2.Dpi -eq $m2.Dpi) "CrossDPI [$label] SWP->D2 DPI=$($s2.Dpi) (expect $($m2.Dpi))"
    Check ($dw -le 2.0 -and $dh -le 2.0) "CrossDPI [$label] SWP->D2 DIP size preserved ($($s2.DipW)x$($s2.DipH) vs $($base.DipW)x$($base.DipH))"
    Check ($a2.Count -eq 1) "CrossDPI [$label] SWP->D2 live layout audit clean ($($a2[0]))"
    ShotWindow $winEl "$($DragShotPrefix)$($shotKey)-d2-swp.png"

    # 2. SetWindowPos -> m1 back
    Move-WinSwp $h $m1x $m1y
    $s1 = Get-WinMetrics $h
    $a1 = [WpfUiaNative]::LiveLayoutAudit($h)
    $dw = [Math]::Abs($s1.DipW - $base.DipW); $dh = [Math]::Abs($s1.DipH - $base.DipH)
    Log "DPI [$label] SWP->D1 $($s1.Mon) dpi=$($s1.Dpi) $($s1.PW)x$($s1.PH)px dip=$($s1.DipW)x$($s1.DipH) dDip=$([Math]::Round($dw,1)),$([Math]::Round($dh,1)) $($a1[0])"
    Check ($s1.Dpi -eq $m1.Dpi) "CrossDPI [$label] SWP->D1 DPI=$($s1.Dpi) (expect $($m1.Dpi))"
    Check ($dw -le 2.0 -and $dh -le 2.0) "CrossDPI [$label] SWP->D1 DIP size preserved ($($s1.DipW)x$($s1.DipH) vs $($base.DipW)x$($base.DipH))"
    Check ($a1.Count -eq 1) "CrossDPI [$label] SWP->D1 live layout audit clean ($($a1[0]))"

    # 3. Real mouse drag -> m2
    Drag-WinToMonitor $h $m2
    $d2 = Get-WinMetrics $h
    $ad2 = [WpfUiaNative]::LiveLayoutAudit($h)
    $dw = [Math]::Abs($d2.DipW - $base.DipW); $dh = [Math]::Abs($d2.DipH - $base.DipH)
    Log "DPI [$label] Drag->D2 $($d2.Mon) dpi=$($d2.Dpi) $($d2.PW)x$($d2.PH)px dip=$($d2.DipW)x$($d2.DipH) dDip=$([Math]::Round($dw,1)),$([Math]::Round($dh,1)) $($ad2[0])"
    Check ($d2.Dpi -eq $m2.Dpi) "CrossDPI [$label] Drag->D2 DPI=$($d2.Dpi) (expect $($m2.Dpi))"
    Check ($dw -le 2.0 -and $dh -le 2.0) "CrossDPI [$label] Drag->D2 DIP size preserved ($($d2.DipW)x$($d2.DipH) vs $($base.DipW)x$($base.DipH))"
    Check ($ad2.Count -eq 1) "CrossDPI [$label] Drag->D2 live layout audit clean ($($ad2[0]))"
    ShotWindow $winEl "$($DragShotPrefix)$($shotKey)-d2-drag.png"

    # 4. Real mouse drag -> m1 back
    Drag-WinToMonitor $h $m1
    $d1 = Get-WinMetrics $h
    $ad1 = [WpfUiaNative]::LiveLayoutAudit($h)
    $dw = [Math]::Abs($d1.DipW - $base.DipW); $dh = [Math]::Abs($d1.DipH - $base.DipH)
    Log "DPI [$label] Drag->D1 $($d1.Mon) dpi=$($d1.Dpi) $($d1.PW)x$($d1.PH)px dip=$($d1.DipW)x$($d1.DipH) dDip=$([Math]::Round($dw,1)),$([Math]::Round($dh,1)) $($ad1[0])"
    Check ($d1.Dpi -eq $m1.Dpi) "CrossDPI [$label] Drag->D1 DPI=$($d1.Dpi) (expect $($m1.Dpi))"
    Check ($dw -le 2.0 -and $dh -le 2.0) "CrossDPI [$label] Drag->D1 DIP size preserved ($($d1.DipW)x$($d1.DipH) vs $($base.DipW)x$($base.DipH))"
    Check ($ad1.Count -eq 1) "CrossDPI [$label] Drag->D1 live layout audit clean ($($ad1[0]))"
    ShotWindow $winEl "$($DragShotPrefix)$($shotKey)-d1-back.png"

    if ($testMaxRestore) {
        # Maximize + Restore on m2
        Move-WinSwp $h $m2x $m2y
        [WpfUiaNative]::ShowWindow($h, 3) | Out-Null
        Start-Sleep -Milliseconds 450
        $mx2 = Get-WinMetrics $h
        Check ($mx2.Zoomed -and $mx2.Dpi -eq $m2.Dpi) "CrossDPI [$label] Maximized on D2 (zoom=$($mx2.Zoomed) dpi=$($mx2.Dpi))"
        ShotWindow $winEl "$($DragShotPrefix)$($shotKey)-d2-max.png"
        [WpfUiaNative]::ShowWindow($h, 9) | Out-Null
        Start-Sleep -Milliseconds 450
        $rs2 = Get-WinMetrics $h
        $ars2 = [WpfUiaNative]::LiveLayoutAudit($h)
        $dw = [Math]::Abs($rs2.DipW - $base.DipW); $dh = [Math]::Abs($rs2.DipH - $base.DipH)
        Log "DPI [$label] Restore D2 $($rs2.Mon) dpi=$($rs2.Dpi) $($rs2.PW)x$($rs2.PH)px dip=$($rs2.DipW)x$($rs2.DipH) dDip=$([Math]::Round($dw,1)),$([Math]::Round($dh,1)) $($ars2[0])"
        Check ((-not $rs2.Zoomed) -and $dw -le 2.0 -and $dh -le 2.0) "CrossDPI [$label] Restore on D2 returned to pre-max DIP size ($($rs2.DipW)x$($rs2.DipH))"
        Check ($ars2.Count -eq 1) "CrossDPI [$label] Restore on D2 live layout audit clean ($($ars2[0]))"
        ShotWindow $winEl "$($DragShotPrefix)$($shotKey)-d2-restored.png"

        # Maximize + Restore on m1
        Move-WinSwp $h $m1x $m1y
        [WpfUiaNative]::ShowWindow($h, 3) | Out-Null
        Start-Sleep -Milliseconds 450
        $mx1 = Get-WinMetrics $h
        Check ($mx1.Zoomed -and $mx1.Dpi -eq $m1.Dpi) "CrossDPI [$label] Maximized on D1 (zoom=$($mx1.Zoomed) dpi=$($mx1.Dpi))"
        [WpfUiaNative]::ShowWindow($h, 9) | Out-Null
        Start-Sleep -Milliseconds 450
        $rs1 = Get-WinMetrics $h
        $ars1 = [WpfUiaNative]::LiveLayoutAudit($h)
        $dw = [Math]::Abs($rs1.DipW - $base.DipW); $dh = [Math]::Abs($rs1.DipH - $base.DipH)
        Log "DPI [$label] Restore D1 $($rs1.Mon) dpi=$($rs1.Dpi) $($rs1.PW)x$($rs1.PH)px dip=$($rs1.DipW)x$($rs1.DipH) dDip=$([Math]::Round($dw,1)),$([Math]::Round($dh,1)) $($ars1[0])"
        Check ((-not $rs1.Zoomed) -and $dw -le 2.0 -and $dh -le 2.0) "CrossDPI [$label] Restore on D1 returned to pre-max DIP size ($($rs1.DipW)x$($rs1.DipH))"
        Check ($ars1.Count -eq 1) "CrossDPI [$label] Restore on D1 live layout audit clean ($($ars1[0]))"
    }
}

$proc = $null
try {
    $isAdmin = (New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    Log "Launching $Exe (IS_ADMIN=$isAdmin)"
    $proc = Start-Process -FilePath $Exe -PassThru

    $dpiPair = Get-DifferentDpiMonitors
    if ($dpiPair -eq $null) {
        $monCount = ([WpfUiaNative]::ListMonitors()).Count
        Log "SKIP Cross-DPI two-monitor check (need >=2 monitors at different DPIs; found $monCount monitor(s))"
    } else {
        Log "Cross-DPI monitors detected: $($dpiPair[0].Device) ($($dpiPair[0].Dpi) DPI) <-> $($dpiPair[1].Device) ($($dpiPair[1].Dpi) DPI)"
    }

    # 0. DHCP Reminder popup on fresh portable launch
    $remWin = FindProcWindow $proc.Id '*Before you start*' 12
    Check ($remWin -ne $null) 'DHCP Reminder popup appeared on fresh launch'
    if ($remWin -ne $null) {
        if ($dpiPair -ne $null) {
            Test-WindowCrossDpi 'DhcpReminder' $remWin $dpiPair[0] $dpiPair[1] 'dhcp' $false
        }
        $chkUnderstand = FindById $remWin 'Popup.DhcpReminder.UnderstandCheck' 5
        ToggleEl $chkUnderstand $true
        Start-Sleep -Milliseconds 150
        ShotWindow $remWin 'real-dhcp-reminder.png'
        InvokeEl (FindById $remWin 'Popup.DhcpReminder.ContinueButton' 5)
        Start-Sleep -Milliseconds 300
    }

    # 1. Main window + adapter list populated (with real formatted names)
    $main = FindProcWindow $proc.Id 'IPbind v*' 15
    Check ($main -ne $null) 'Main window loaded'
    if ($main -eq $null) { throw 'Main window did not appear' }
    if ($dpiPair -ne $null) {
        Test-WindowCrossDpi 'Main' $main $dpiPair[0] $dpiPair[1] 'main' $true
    }
    if ($CrossDpiOnly) {
        if ($dpiPair -ne $null) {
            InvokeEl (FindById $main 'Main.SettingsButton' 5)
            $sw = FindProcWindow $proc.Id 'Settings - IPbind*' 10
            if ($sw -ne $null) { Test-WindowCrossDpi 'Settings' $sw $dpiPair[0] $dpiPair[1] 'settings' $false; InvokeEl (FindById $sw 'Settings.CloseButton' 5); Start-Sleep -Milliseconds 300 }
            InvokeEl (FindById $main 'Main.CidrHelpLink' 5)
            $hw = FindProcWindow $proc.Id 'Help - IPbind*' 10
            if ($hw -ne $null) { Test-WindowCrossDpi 'Help' $hw $dpiPair[0] $dpiPair[1] 'help' $false; InvokeEl (FindById $hw 'Help.CloseButton' 5); Start-Sleep -Milliseconds 300 }
            InvokeEl (FindById $main 'Main.AboutButton' 5)
            $aw = FindProcWindow $proc.Id 'About IPbind*' 10
            if ($aw -ne $null) { Test-WindowCrossDpi 'About' $aw $dpiPair[0] $dpiPair[1] 'about' $false; InvokeEl (FindById $aw 'About.CloseButton' 5); Start-Sleep -Milliseconds 300 }
        }
        return
    }

    $combo = FindById $main 'Main.AdapterCombo' 5
    Check ($combo -ne $null) 'Main.AdapterCombo found'
    $exp = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $exp.Expand()
    Start-Sleep -Milliseconds 250
    $items = $combo.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    $names = @(); foreach ($it in $items) { $names += $it.Current.Name }
    Check ($items.Count -ge 1 -and -not ($names -contains 'IPbind.Adapter')) "Adapter list populated ($($items.Count) item(s): $($names -join '; '))"
    $exp.Collapse()
    Start-Sleep -Milliseconds 150

    # 2. Settings window: General, Gateway, Storage tabs + enable Gateway
    InvokeEl (FindById $main 'Main.SettingsButton' 5)
    $settingsWin = FindProcWindow $proc.Id 'Settings - IPbind*' 10
    Check ($settingsWin -ne $null) 'Settings window opened'

    $tabGeneral = FindById $settingsWin 'Settings.Tab.General' 5
    $tabGateway = FindById $settingsWin 'Settings.Tab.Gateway' 5
    $tabStorage = FindById $settingsWin 'Settings.Tab.Storage' 5
    Check ($tabGeneral -ne $null -and $tabGateway -ne $null) 'Settings General and Gateway tabs present'
    Check ($tabStorage -ne $null) 'Settings Storage tab present (portable copy)'

    $tabStorage.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 200
    $locEl = FindById $settingsWin 'Settings.StorageLocationText' 5
    Check ($locEl -ne $null -and $locEl.Current.Name -like '*.settings.ini') "StorageLocation shown: $($locEl.Current.Name)"
    ShotWindow $settingsWin 'real-settings-storage.png'

    $tabGateway.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 200
    ToggleEl (FindById $settingsWin 'Settings.GatewayEnableCheck' 5) $true
    SetVal (FindById $settingsWin 'Settings.GatewayAddressText' 5) '192.168.1.1'
    InvokeEl (FindById $settingsWin 'Settings.SaveButton' 5)
    Start-Sleep -Milliseconds 200
    ShotWindow $settingsWin 'real-settings-gateway.png'
    if ($dpiPair -ne $null) { Test-WindowCrossDpi 'Settings' $settingsWin $dpiPair[0] $dpiPair[1] 'settings' $false }
    InvokeEl (FindById $settingsWin 'Settings.CloseButton' 5)
    Start-Sleep -Milliseconds 300

    # 3. Gateway status link on Main opens Settings directly to Gateway tab
    $gwLink = FindById $main 'Main.GatewayLink' 5
    Check ($gwLink -ne $null) 'Main.GatewayLink visible when gateway enabled'
    InvokeEl $gwLink
    $settingsWin2 = FindProcWindow $proc.Id 'Settings - IPbind*' 10
    $tabGw2 = FindById $settingsWin2 'Settings.Tab.Gateway' 5
    $gwSel = $tabGw2.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
    Check $gwSel 'Gateway status link opened Settings directly to Gateway tab'
    ToggleEl (FindById $settingsWin2 'Settings.GatewayEnableCheck' 5) $false
    InvokeEl (FindById $settingsWin2 'Settings.SaveButton' 5)
    Start-Sleep -Milliseconds 150
    InvokeEl (FindById $settingsWin2 'Settings.CloseButton' 5)
    Start-Sleep -Milliseconds 300

    # 4. About window + Privacy Consent popup
    InvokeEl (FindById $main 'Main.AboutButton' 5)
    $aboutWin = FindProcWindow $proc.Id 'About IPbind*' 10
    Check ($aboutWin -ne $null) 'About window opened'
    ShotWindow $aboutWin 'real-about.png'
    if ($dpiPair -ne $null) { Test-WindowCrossDpi 'About' $aboutWin $dpiPair[0] $dpiPair[1] 'about' $false }
    $chkLaunch = FindById $aboutWin 'About.LaunchUpdateCheck' 5
    $preState = $chkLaunch.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    Log "About.LaunchUpdateCheck preState=$preState"
    if ($preState -eq [System.Windows.Automation.ToggleState]::On) { ToggleEl $chkLaunch $false; Start-Sleep -Milliseconds 200 }
    ToggleEl $chkLaunch $true
    $privWin = FindProcWindow $proc.Id '*privacy*' 10
    if ($privWin -eq $null) { Log ("Open windows: " + (([WpfUiaNative]::ListProcessWindows($proc.Id)) -join ' || ')) }
    Check ($privWin -ne $null) 'Privacy Consent popup appeared when enabling launch update check'
    if ($privWin -ne $null) {
        InvokeEl (FindById $privWin 'Popup.Privacy.CancelButton' 5)
        Start-Sleep -Milliseconds 300
    }
    InvokeEl (FindById $aboutWin 'About.CloseButton' 5)
    Start-Sleep -Milliseconds 300

    # 5. CIDR hyperlink -> Help window -> Export PDF via SaveFileDialog
    $cidrLink = FindById $main 'Main.CidrHelpLink' 5
    Check ($cidrLink -ne $null) 'Main.CidrHelpLink found'
    InvokeEl $cidrLink
    $helpWin = FindProcWindow $proc.Id 'Help - IPbind*' 10
    Check ($helpWin -ne $null) 'Help window opened from CIDR link'
    $helpTitle = FindById $helpWin 'Help.TopicTitle' 5
    Check ($helpTitle -ne $null -and $helpTitle.Current.Name -like '*CIDR*') "Help opened to CIDR topic ($($helpTitle.Current.Name))"
    ShotWindow $helpWin 'real-help-cidr.png'
    if ($dpiPair -ne $null) { Test-WindowCrossDpi 'Help' $helpWin $dpiPair[0] $dpiPair[1] 'help' $false }

    $pdfTarget = Join-Path $OutDir 'uia-cidr.pdf'
    if (Test-Path $pdfTarget) { Remove-Item $pdfTarget -Force }
    InvokeEl (FindById $helpWin 'Help.ExportPdfButton' 5)
    $saveDlg = FindProcWindow $proc.Id 'Export Help Topic to PDF' 10
    Check ($saveDlg -ne $null) 'Export PDF Save dialog opened'
    if ($saveDlg -ne $null) {
        $editCond = New-Object System.Windows.Automation.AndCondition(
            (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, '1001')),
            (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit))
        )
        $fileEdit = $saveDlg.FindFirst($TS::Descendants, $editCond)
        if ($fileEdit -eq $null) {
            $fileEdit = $saveDlg.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)))
        }
        if ($fileEdit -ne $null) {
            [WpfUiaNative]::SetForegroundWindow([IntPtr]$saveDlg.Current.NativeWindowHandle) | Out-Null
            Start-Sleep -Milliseconds 150
            [System.Windows.Forms.SendKeys]::SendWait('%n')
            Start-Sleep -Milliseconds 120
            [System.Windows.Forms.Clipboard]::SetText($pdfTarget)
            [System.Windows.Forms.SendKeys]::SendWait('^a')
            Start-Sleep -Milliseconds 80
            [System.Windows.Forms.SendKeys]::SendWait('^v')
            Start-Sleep -Milliseconds 150
            [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
            Start-Sleep -Milliseconds 900
        }
    }
    $pdfOk = (Test-Path $pdfTarget) -and ((Get-Item $pdfTarget).Length -gt 2000)
    if ($pdfOk) {
        $rawPdf = [IO.File]::ReadAllText($pdfTarget, [Text.Encoding]::ASCII)
        $pdfOk = $rawPdf.StartsWith('%PDF-1.4') -and $rawPdf.Contains('%%EOF') -and $rawPdf.Contains('255.255.255.0')
    }
    Check $pdfOk "Export PDF wrote valid PDF to $pdfTarget"
    InvokeEl (FindById $helpWin 'Help.CloseButton' 5)
    Start-Sleep -Milliseconds 300

    # 6. Real Test-LAN Apply of 2 static IPs + Return to DHCP
    if (-not $SkipTestLan) {
        $combo = FindById $main 'Main.AdapterCombo' 5
        $exp = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
        $exp.Expand()
        Start-Sleep -Milliseconds 250
        $items = $combo.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
        $picked = $false
        foreach ($it in $items) {
            if ($it.Current.Name -like "*$TestAdapter*") {
                $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                $picked = $true
                break
            }
        }
        $exp.Collapse()
        Check $picked "Selected adapter '$TestAdapter'"

        $ipBox = FindById $main 'Main.IpListTextBox' 5
        SetVal $ipBox ("10.10.10.98/24" + [Environment]::NewLine + "192.168.1.98/24")
        Start-Sleep -Milliseconds 200

        InvokeEl (FindById $main 'Main.ApplyButton' 5)
        Start-Sleep -Seconds 5

        $ipsAfterApply = @(Get-NetIPAddress -InterfaceAlias $TestAdapter -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -ExpandProperty IPAddress)
        Log "Test-LAN IPv4 after Apply: $($ipsAfterApply -join ', ')"
        Check (($ipsAfterApply -contains '10.10.10.98') -and ($ipsAfterApply -contains '192.168.1.98')) 'Test-LAN has both 10.10.10.98 and 192.168.1.98 after Apply'
        ShotWindow $main 'real-main-after-apply.png'

        InvokeEl (FindById $main 'Main.ReturnToDhcpButton' 5)
        Start-Sleep -Seconds 5

        $ipsAfterReturn = @(Get-NetIPAddress -InterfaceAlias $TestAdapter -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -ExpandProperty IPAddress)
        $ifaceAfterReturn = Get-NetIPInterface -InterfaceAlias $TestAdapter -AddressFamily IPv4
        Log "Test-LAN IPv4 after Return: $($ipsAfterReturn -join ', ') | Dhcp=$($ifaceAfterReturn.Dhcp)"
        Check ((-not ($ipsAfterReturn -contains '10.10.10.98')) -and (-not ($ipsAfterReturn -contains '192.168.1.98')) -and ($ifaceAfterReturn.Dhcp -eq 'Enabled')) 'Test-LAN static IPs removed and DHCP Enabled after Return'
        ShotWindow $main 'real-main-after-return.png'
    }
}
catch {
    $script:failed++
    Log "EXCEPTION: $($_.Exception.ToString())"
}
finally {
    if ($proc -ne $null -and -not $proc.HasExited) {
        try {
            # Close any open owned dialogs first via WM_CLOSE (0x0010), then main window, then Kill
            foreach ($entry in ([WpfUiaNative]::ListProcessWindows($proc.Id))) {
                $h = [IntPtr][long]($entry.Split('|', 2)[0])
                [WpfUiaNative]::PostMessage($h, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
            }
            Start-Sleep -Milliseconds 600
        } catch { }
        if (-not $proc.HasExited) {
            try { $proc.Kill(); $proc.WaitForExit(3000) | Out-Null } catch { }
        }
    }
    Log "UIA_SUMMARY: $($script:passed) passed, $($script:failed) failed."
    Set-Content -Path $donePath -Value "passed=$($script:passed) failed=$($script:failed)" -Encoding UTF8
}
exit $(if ($script:failed -eq 0) { 0 } else { 1 })
