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
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageStr(IntPtr h, uint msg, IntPtr w, string l);
    [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr hDlg, int nIDDlgItem);
    [DllImport("user32.dll")] public static extern int GetDlgCtrlID(IntPtr hCtl);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int max);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc cb, IntPtr l);

    public static IntPtr FindSaveDialogEdit(IntPtr hDlg) {
        IntPtr byId = IntPtr.Zero;
        IntPtr firstEdit = IntPtr.Zero;
        EnumChildWindows(hDlg, delegate(IntPtr h, IntPtr l) {
            var sb = new System.Text.StringBuilder(64);
            GetClassName(h, sb, sb.Capacity);
            if (string.Equals(sb.ToString(), "Edit", StringComparison.OrdinalIgnoreCase)) {
                int id = GetDlgCtrlID(h);
                if (id == 1001 || id == 1148) { byId = h; return false; }
                if (firstEdit == IntPtr.Zero) firstEdit = h;
            }
            return true;
        }, IntPtr.Zero);
        return byId != IntPtr.Zero ? byId : firstEdit;
    }

    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr hWnd);
    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageGetText(IntPtr h, uint msg, IntPtr w, StringBuilder l);

    public static string ClassOf(IntPtr h) {
        if (h == IntPtr.Zero) return "";
        var sb = new System.Text.StringBuilder(128);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string GetTextWm(IntPtr h) {
        if (h == IntPtr.Zero) return "";
        var sb = new System.Text.StringBuilder(2048);
        SendMessageGetText(h, 0x000D, (IntPtr)sb.Capacity, sb);
        return sb.ToString();
    }

    public static string ParentChain(IntPtr h) {
        var parts = new List<string>();
        IntPtr cur = h;
        for (int i = 0; i < 6 && cur != IntPtr.Zero; i++) {
            parts.Add(ClassOf(cur) + "#" + GetDlgCtrlID(cur) + "@" + cur.ToInt64());
            cur = GetParent(cur);
        }
        return string.Join(" <- ", parts.ToArray());
    }

    // Real filename Edit under FileNameControlHost. Never returns a ComboBox/ComboBoxEx wrapper.
    public static IntPtr FindFilenameEdit(IntPtr host) {
        IntPtr found = IntPtr.Zero;
        IntPtr anyEdit = IntPtr.Zero;
        if (host == IntPtr.Zero) return IntPtr.Zero;
        if (string.Equals(ClassOf(host), "Edit", StringComparison.OrdinalIgnoreCase)) return host;
        EnumChildWindows(host, delegate(IntPtr h, IntPtr l) {
            if (!string.Equals(ClassOf(h), "Edit", StringComparison.OrdinalIgnoreCase)) return true;
            IntPtr parent = GetParent(h);
            string pc = ClassOf(parent);
            bool underCombo = pc.Equals("ComboBox", StringComparison.OrdinalIgnoreCase) || pc.Equals("ComboBoxEx32", StringComparison.OrdinalIgnoreCase);
            int id = GetDlgCtrlID(h);
            if (underCombo && (id == 1001 || id == 1148 || found == IntPtr.Zero)) { found = h; if (id == 1001 || id == 1148) return false; }
            if (anyEdit == IntPtr.Zero) anyEdit = h;
            return true;
        }, IntPtr.Zero);
        return found != IntPtr.Zero ? found : anyEdit;
    }

    public static IntPtr FindFilenameWrapper(IntPtr host, IntPtr edit) {
        if (edit != IntPtr.Zero) {
            IntPtr parent = GetParent(edit);
            string pc = ClassOf(parent);
            if (pc.Equals("ComboBox", StringComparison.OrdinalIgnoreCase) || pc.Equals("ComboBoxEx32", StringComparison.OrdinalIgnoreCase)) return parent;
        }
        if (host != IntPtr.Zero && !string.Equals(ClassOf(host), "Edit", StringComparison.OrdinalIgnoreCase)) return host;
        return IntPtr.Zero;
    }

    public static string DescribeChildren(IntPtr hDlg) {
        var list = new List<string>();
        EnumChildWindows(hDlg, delegate(IntPtr h, IntPtr l) {
            var cls = new System.Text.StringBuilder(128);
            GetClassName(h, cls, cls.Capacity);
            var txt = new System.Text.StringBuilder(512);
            GetWindowText(h, txt, txt.Capacity);
            int id = GetDlgCtrlID(h);
            list.Add(cls.ToString() + "#" + id + "@" + h.ToInt64() + " parent=" + GetParent(h).ToInt64() + "='" + txt.ToString() + "'");
            return true;
        }, IntPtr.Zero);
        return string.Join(" | ", list.ToArray());
    }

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

# D2: CI passes a relative -OutDir (.\wpf-uia-out). The Save dialog resolves a relative
# file name against its own folder, not this script's location, so make OutDir absolute first.
$OutDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)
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

function Move-WinInteractive([IntPtr]$h, $targetMon) {
    # Interactive-move simulation on IPbind's own HWND only (zero global input):
    # WM_ENTERSIZEMOVE (0x0231) -> stepped SetWindowPos across the monitor boundary -> WM_EXITSIZEMOVE (0x0232).
    $m = Get-WinMetrics $h
    $tw = $targetMon.WorkR - $targetMon.WorkL
    $th = $targetMon.WorkB - $targetMon.WorkT
    $destX = $targetMon.WorkL + [int]([Math]::Min(160, $tw * 0.15))
    $destY = $targetMon.WorkT + [int]([Math]::Min(120, $th * 0.15))
    [WpfUiaNative]::SendMessage($h, 0x0231, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
    $steps = 16
    for ($i = 1; $i -le $steps; $i++) {
        $nx = [int]($m.X + ($destX - $m.X) * $i / $steps)
        $ny = [int]($m.Y + ($destY - $m.Y) * $i / $steps)
        [WpfUiaNative]::SetWindowPos($h, [IntPtr]::Zero, $nx, $ny, 0, 0, 0x0015) | Out-Null
        Start-Sleep -Milliseconds 20
    }
    [WpfUiaNative]::SendMessage($h, 0x0232, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
    Start-Sleep -Milliseconds 500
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

    # 3. Interactive move (WM_ENTERSIZEMOVE + stepped SetWindowPos + WM_EXITSIZEMOVE) -> m2
    Move-WinInteractive $h $m2
    $d2 = Get-WinMetrics $h
    $ad2 = [WpfUiaNative]::LiveLayoutAudit($h)
    $dw = [Math]::Abs($d2.DipW - $base.DipW); $dh = [Math]::Abs($d2.DipH - $base.DipH)
    Log "DPI [$label] Drag->D2 $($d2.Mon) dpi=$($d2.Dpi) $($d2.PW)x$($d2.PH)px dip=$($d2.DipW)x$($d2.DipH) dDip=$([Math]::Round($dw,1)),$([Math]::Round($dh,1)) $($ad2[0])"
    Check ($d2.Dpi -eq $m2.Dpi) "CrossDPI [$label] Drag->D2 DPI=$($d2.Dpi) (expect $($m2.Dpi))"
    Check ($dw -le 2.0 -and $dh -le 2.0) "CrossDPI [$label] Drag->D2 DIP size preserved ($($d2.DipW)x$($d2.DipH) vs $($base.DipW)x$($base.DipH))"
    Check ($ad2.Count -eq 1) "CrossDPI [$label] Drag->D2 live layout audit clean ($($ad2[0]))"
    ShotWindow $winEl "$($DragShotPrefix)$($shotKey)-d2-drag.png"

    # 4. Interactive move -> m1 back
    Move-WinInteractive $h $m1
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
        $chkAgain = FindById $remWin 'Popup.DhcpReminder.DontShowCheck' 5
        $btnCont = FindById $remWin 'Popup.DhcpReminder.ContinueButton' 5
        $ackState = if ($chkUnderstand -ne $null) { $chkUnderstand.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState } else { 'missing' }
        $againState = if ($chkAgain -ne $null) { $chkAgain.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState } else { 'missing' }
        Check ("$ackState" -eq 'Off') "Startup warning acknowledgement starts unchecked (state=$ackState)"
        Check ("$againState" -eq 'Off') "Startup warning dont-show starts unchecked (state=$againState)"
        Check ($btnCont -ne $null -and -not $btnCont.Current.IsEnabled) 'Startup warning Continue starts disabled until acknowledgement is ticked'
        ToggleEl $chkUnderstand $true
        Start-Sleep -Milliseconds 150
        Check ($btnCont -ne $null -and $btnCont.Current.IsEnabled) 'Startup warning Continue enables after acknowledgement is ticked'
        Start-Sleep -Milliseconds 150
        ShotWindow $remWin 'real-dhcp-reminder.png'
        InvokeEl (FindById $remWin 'Popup.DhcpReminder.ContinueButton' 5)
        Start-Sleep -Milliseconds 300
    }

    # 1. Main window + adapter list populated (with real formatted names)
    $main = FindProcWindow $proc.Id 'IPbind* v*' 15
    Check ($main -ne $null) 'Main window loaded'
    if ($main -ne $null) {
        $fAbout = FindById $main 'Main.AboutButton' 5
        $fHelp = FindById $main 'Main.HelpButton' 5
        $fSettings = FindById $main 'Main.SettingsButton' 5
        Check ($fHelp -ne $null) 'Main footer Help button present (Main.HelpButton)'
        if ($fAbout -ne $null -and $fHelp -ne $null -and $fSettings -ne $null) {
            $ax = $fAbout.Current.BoundingRectangle.X
            $hx = $fHelp.Current.BoundingRectangle.X
            $sx = $fSettings.Current.BoundingRectangle.X
            Check ($ax -lt $hx -and $hx -lt $sx) "Main footer order is About, Help, Settings (x=$ax,$hx,$sx)"
        } else { Check $false 'Main footer About, Help, Settings all present' }
        if ($fHelp -ne $null) {
            InvokeAsync $fHelp
            $helpWin = FindProcWindow $proc.Id 'Help - IPbind*' 8
            Check ($helpWin -ne $null) 'Footer Help opens the Help window'
            if ($helpWin -ne $null) {
                $helpWin.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
                Start-Sleep -Milliseconds 300
            }
        }
    }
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
    # D2: the list must equal the wired (non-virtual Ethernet) adapters Windows reports,
    # the same filter as MainForm.LoadAdapters. A runner with no wired NIC correctly lists none.
    $virtualRe = 'virtual|hyper-?v|vmware|vbox|virtualbox|tap-|tunnel|vpn|loopback|wan miniport|bluetooth|pseudo|wi-?fi|wireless|cellular|wwan'
    $allNics = @([System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() | Where-Object { $_.NetworkInterfaceType -ne 'Loopback' })
    $wiredNics = @($allNics | Where-Object {
        ($_.NetworkInterfaceType -in @('Ethernet','GigabitEthernet','FastEthernetT','FastEthernetFx')) -and ($_.Description -notmatch $virtualRe)
    })
    Log ("Windows adapters: " + (($allNics | ForEach-Object { "$($_.Name) [$($_.NetworkInterfaceType)] $($_.Description) ($($_.OperationalStatus))" }) -join '; '))
    $shown = @($names | Where-Object { $_ -and $_ -ne 'IPbind.Adapter' })
    $missingWired = @($wiredNics | Where-Object { $n = $_.Name; -not ($shown | Where-Object { $_ -like "$n*" }) })
    Check ($missingWired.Count -eq 0 -and $shown.Count -eq $wiredNics.Count -and -not ($names -contains 'IPbind.Adapter')) "Adapter list matches Windows wired adapters ($($shown.Count) shown, $($wiredNics.Count) wired): $($names -join '; ')"
    if ($wiredNics.Count -eq 0) {
        $excluded = @($allNics | ForEach-Object { "$($_.Name) [$($_.NetworkInterfaceType)] $($_.Description)" })
        Log ("NO ELIGIBLE WIRED ADAPTERS: wired list is empty because every non-loopback adapter is non-Ethernet or matches the virtual/Hyper-V filter. Empty combo is the app no-adapter state. Excluded or other adapters: " + ($excluded -join '; '))
        Check ($shown.Count -eq 0) "No-adapter state: combo shows 0 wired adapters when Windows has 0 eligible wired adapters (shown=$($shown.Count))"
    } else {
        Check ($shown.Count -gt 0) "Adapter list populated with real wired adapters ($($shown.Count) shown)"
    }
    # Prove the combo can populate even when the wired filter hides every adapter (CI runners often have only Hyper-V NICs).
    $showAll = FindById $main 'Main.ShowAllAdaptersCheck' 5
    Check ($showAll -ne $null) 'Main.ShowAllAdaptersCheck found'
    if ($showAll -ne $null) {
        ToggleEl $showAll $true
        Start-Sleep -Milliseconds 400
        $exp.Expand()
        Start-Sleep -Milliseconds 250
        $allItems = $combo.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
        $allNames = @(); foreach ($it in $allItems) { $allNames += $it.Current.Name }
        $shownAll = @($allNames | Where-Object { $_ -and $_ -ne 'IPbind.Adapter' })
        $missingAll = @($allNics | Where-Object { $n = $_.Name; -not ($shownAll | Where-Object { $_ -like "$n*" }) })
        Log ("Show all adapters: $($shownAll.Count) shown, $($allNics.Count) non-loopback Windows adapters: $($allNames -join '; ')")
        if ($allNics.Count -gt 0) {
            Check ($shownAll.Count -gt 0 -and $missingAll.Count -eq 0 -and $shownAll.Count -eq $allNics.Count) "Show all adapters populates the list ($($shownAll.Count) shown, $($allNics.Count) non-loopback)"
        } else {
            Log 'NO NON-LOOPBACK ADAPTERS: Show all cannot prove population from real adapters; fake-network launch follows'
        }
        $exp.Collapse()
        ToggleEl $showAll $false
        Start-Sleep -Milliseconds 300
    }
    if ($allNics.Count -eq 0) {
        $fakeProc = Start-Process -FilePath $Exe -ArgumentList '--fake-net' -PassThru
        $fakeMain = FindProcWindow $fakeProc.Id 'IPbind* v*' 15
        Check ($fakeMain -ne $null) 'Fake-network main window loaded'
        if ($fakeMain -ne $null) {
            $fakeCombo = FindById $fakeMain 'Main.AdapterCombo' 5
            $fakeExp = $fakeCombo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
            $fakeExp.Expand()
            Start-Sleep -Milliseconds 250
            $fakeItems = $fakeCombo.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
            $fakeNames = @(); foreach ($it in $fakeItems) { $fakeNames += $it.Current.Name }
            Check (($fakeNames | Where-Object { $_ -like 'Onboard Ethernet*' }).Count -gt 0) "Fake-network adapter list populated ($($fakeNames -join '; '))"
            $fakeExp.Collapse()
        }
        if ($fakeProc -ne $null -and -not $fakeProc.HasExited) { $fakeProc.CloseMainWindow() | Out-Null; Start-Sleep -Milliseconds 400; if (-not $fakeProc.HasExited) { Stop-Process -Id $fakeProc.Id -Force -ErrorAction SilentlyContinue } }
    }

    # 2. Settings window: General, Gateway, Storage tabs + enable Gateway
    InvokeEl (FindById $main 'Main.SettingsButton' 5)
    $settingsWin = FindProcWindow $proc.Id 'Settings - IPbind*' 10
    Check ($settingsWin -ne $null) 'Settings window opened'

    $tabGeneral = FindById $settingsWin 'Settings.Tab.General' 5
    $tabGateway = FindById $settingsWin 'Settings.Tab.Gateway' 5
    $tabStorage = FindById $settingsWin 'Settings.Tab.Storage' 5
    Check ($tabGeneral -ne $null -and $tabGateway -ne $null) 'Settings General and Gateway tabs present'

    $tabGeneral.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 200
    $themeCombo = FindById $settingsWin 'Settings.ThemeCombo' 5
    Check ($themeCombo -ne $null) 'Theme: Settings.ThemeCombo exists on General tab'
    if ($themeCombo -ne $null) {
        $themeBg = {
            param([string]$shot)
            ShotWindow $main $shot
            $shotPath = Join-Path $OutDir $shot
            if (-not (Test-Path $shotPath)) { return 'missing' }
            $bmp = New-Object System.Drawing.Bitmap $shotPath
            try {
                # Count the two theme background colors across a grid of the main window.
                $darkCount = 0; $lightCount = 0
                for ($x = 4; $x -lt $bmp.Width; $x += 12) {
                    for ($y = 4; $y -lt $bmp.Height; $y += 12) {
                        $c = $bmp.GetPixel($x, $y)
                        if ($c.R -eq 0x1E -and $c.G -eq 0x1F -and $c.B -eq 0x21) { $darkCount++ }
                        if ($c.R -eq 0xF3 -and $c.G -eq 0xF3 -and $c.B -eq 0xF1) { $lightCount++ }
                    }
                }
                if ($lightCount -gt $darkCount -and $lightCount -gt 0) { return 'Light' }
                if ($darkCount -gt $lightCount -and $darkCount -gt 0) { return 'Dark' }
                return 'Unknown'
            } finally { $bmp.Dispose() }
        }
        $chooseTheme = {
            param([string]$label)
            $expand = $themeCombo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
            $expand.Expand()
            Start-Sleep -Milliseconds 250
            $items = $themeCombo.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
            $found = $false
            foreach ($item in $items) {
                if ($item.Current.Name -eq $label) {
                    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                    $found = $true
                }
            }
            $expand.Collapse()
            Start-Sleep -Milliseconds 350
            return $found
        }
        $pickedDark = & $chooseTheme 'Dark'
        $beforeTheme = & $themeBg 'theme-main-dark.png'
        $pickedLight = & $chooseTheme 'Light'
        $afterTheme = & $themeBg 'theme-main-light.png'
        Check ($pickedDark -and $pickedLight -and $beforeTheme -eq 'Dark' -and $afterTheme -eq 'Light') "Theme: switching to Light changes the main window background live ($beforeTheme -> $afterTheme)"
        $restoredTheme = & $chooseTheme 'Dark'
        $restoredBg = & $themeBg 'theme-main-dark-restored.png'
        Check ($restoredTheme -and $restoredBg -eq 'Dark') "Theme: switching back to Dark restores the main window background ($restoredBg)"
    }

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
    $aboutBeforeStatus = $null
    if ($aboutWin -ne $null) { $aboutBeforeStatus = Get-WinMetrics ([IntPtr]$aboutWin.Current.NativeWindowHandle) }
    $siteLink = FindById $aboutWin 'About.SiteLink' 3
    $ghLink   = FindById $aboutWin 'About.GitHubLink' 3
    $authLink = FindById $aboutWin 'About.AuthorLink' 3
    $licLink  = FindById $aboutWin 'About.LicenseLink' 3
    Check ($siteLink -ne $null -and $ghLink -ne $null -and $authLink -ne $null -and $licLink -ne $null) 'H2: About has site, GitHub, author, and license hyperlinks'
    $btnCheck = FindById $aboutWin 'About.CheckUpdatesButton' 5
    $btnClose = FindById $aboutWin 'About.CloseButton' 5
    Check ($btnCheck -ne $null -and $btnClose -ne $null -and $btnCheck.Current.BoundingRectangle.Left -lt $btnClose.Current.BoundingRectangle.Left) 'H2: About Check for updates is on the left and Close is on the right'
    InvokeEl $btnCheck
    $stDeadline = (Get-Date).AddSeconds(12)
    $stText = ''
    while ((Get-Date) -lt $stDeadline) {
        $stEl = FindById $aboutWin 'About.StatusText' 1
        if ($stEl -ne $null) { $stText = $stEl.Current.Name }
        if (-not [string]::IsNullOrWhiteSpace($stText) -and $stText -ne 'Checking...') { break }
        Start-Sleep -Milliseconds 250
    }
    Check (-not [string]::IsNullOrWhiteSpace($stText) -and -not ($stText -like 'You are running*')) "C1: About Check for updates ran real UpdateChecker.Check (status='$stText')"
    if ($dpiPair -ne $null -and $aboutBeforeStatus -ne $null) {
        $aboutAfterStatus = Get-WinMetrics ([IntPtr]$aboutWin.Current.NativeWindowHandle)
        $stEl2 = FindById $aboutWin 'About.StatusText' 2
        $stOff = $true
        $stBottom = 0
        $winBottom = 0
        if ($stEl2 -ne $null) {
            $stOff = $stEl2.Current.IsOffscreen
            $sr = $stEl2.Current.BoundingRectangle
            $stBottom = $sr.Bottom
        }
        $wr = $aboutWin.Current.BoundingRectangle
        $winBottom = $wr.Bottom
        $grew = ($aboutAfterStatus.DipH -gt ($aboutBeforeStatus.DipH + 4))
        $inside = (-not $stOff) -and ($stEl2 -ne $null) -and ($stBottom -le ($winBottom + 1))
        Log ("About status after DPI: beforeDipH=" + $aboutBeforeStatus.DipH + " afterDipH=" + $aboutAfterStatus.DipH + " statusOffscreen=" + $stOff + " statusBottom=" + $stBottom + " winBottom=" + $winBottom)
        Check ($grew -and $inside) ("About grows for the status line after a DPI move and does not clip it (beforeDipH=" + $aboutBeforeStatus.DipH + " afterDipH=" + $aboutAfterStatus.DipH + " offscreen=" + $stOff + ")")
    }
    $chkLaunch = FindById $aboutWin 'About.LaunchUpdateCheck' 5
    Check ($chkLaunch -ne $null -and $chkLaunch.Current.Name -eq 'Check for updates at launch (recommended)') "H2: About checkbox label matches standard ($($chkLaunch.Current.Name))"
    $preState = $chkLaunch.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    Log "About.LaunchUpdateCheck preState=$preState"
    if ($preState -eq [System.Windows.Automation.ToggleState]::On) {
        ToggleEl $chkLaunch $false
        $tDl = (Get-Date).AddSeconds(3)
        while ((Get-Date) -lt $tDl) {
            Start-Sleep -Milliseconds 150
            if ($chkLaunch.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq [System.Windows.Automation.ToggleState]::Off) { break }
        }
    }
    $midState = $chkLaunch.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    Log "About.LaunchUpdateCheck midState=$midState"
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

    $pdfTestStart = Get-Date
    $pdfTarget = Join-Path $OutDir 'uia-cidr.pdf'
    if (Test-Path $pdfTarget) { Remove-Item $pdfTarget -Force }
    InvokeEl (FindById $helpWin 'Help.ExportPdfButton' 5)
    $saveDlg = FindProcWindow $proc.Id 'Export Help Topic to PDF' 10
    Check ($saveDlg -ne $null) 'Export PDF Save dialog opened'
    if ($saveDlg -ne $null) {
        $hSaveDlg = [IntPtr]$saveDlg.Current.NativeWindowHandle
        Start-Sleep -Milliseconds 500
        $hSaveOk = [WpfUiaNative]::GetDlgItem($hSaveDlg, 1)
        $hHost = [IntPtr]::Zero
        $fnHost = $null
        try {
            $fnHost = $saveDlg.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'FileNameControlHost')))
            if ($fnHost -ne $null) { $hHost = [IntPtr]$fnHost.Current.NativeWindowHandle }
        } catch { Log ("Export PDF filename host lookup failed: " + $_.Exception.Message) }
        $hEdit = [WpfUiaNative]::FindFilenameEdit($hHost)
        $hWrapper = [WpfUiaNative]::FindFilenameWrapper($hHost, $hEdit)
        Log ("Export PDF FileNameControlHost hwnd=" + $hHost.ToInt64() + " class=" + [WpfUiaNative]::ClassOf($hHost) + " chain=" + [WpfUiaNative]::ParentChain($hHost))
        Log ("Export PDF filename Edit hwnd=" + $hEdit.ToInt64() + " class=" + [WpfUiaNative]::ClassOf($hEdit) + " chain=" + [WpfUiaNative]::ParentChain($hEdit))
        Log ("Export PDF filename wrapper hwnd=" + $hWrapper.ToInt64() + " class=" + [WpfUiaNative]::ClassOf($hWrapper))
        Log ("Export PDF dialog children before edit: " + [WpfUiaNative]::DescribeChildren($hSaveDlg))
        Log ("Export PDF target=" + $pdfTarget + " existsDir=" + (Test-Path $OutDir) + " targetExists=" + (Test-Path $pdfTarget))
        $editClassOk = ($hEdit -ne [IntPtr]::Zero) -and ([WpfUiaNative]::ClassOf($hEdit) -eq 'Edit')
        Check ($editClassOk -and $hSaveOk -ne [IntPtr]::Zero) "Export PDF filename Edit and Save controls found (edit class=$([WpfUiaNative]::ClassOf($hEdit)))"
        if ($editClassOk -and $hSaveOk -ne [IntPtr]::Zero) {
            # UIA ValuePattern and InvokePattern are not exposed on the Vista-style filename pane or Save pane.
            # WM_SETTEXT changes the Edit text but does not notify the dialog model. Notify the ComboBox parent
            # with EN_CHANGE and the ComboBox's parent with CBN_EDITCHANGE, then confirm with WM_COMMAND IDOK.
            $before = [WpfUiaNative]::GetTextWm($hEdit)
            Log ("Export PDF WM_GETTEXT before set: '" + $before + "'")
            [WpfUiaNative]::SendMessageStr($hEdit, 0x000C, [IntPtr]::Zero, $pdfTarget) | Out-Null
            $hCombo = [WpfUiaNative]::GetParent($hEdit)
            $hComboParent = [WpfUiaNative]::GetParent($hCombo)
            $editId = [WpfUiaNative]::GetDlgCtrlID($hEdit)
            $comboId = [WpfUiaNative]::GetDlgCtrlID($hCombo)
            $enChange = [IntPtr]((0x0300 -shl 16) -bor ($editId -band 0xFFFF))
            $cbnEditChange = [IntPtr]((5 -shl 16) -bor ($comboId -band 0xFFFF))
            [WpfUiaNative]::SendMessage($hCombo, 0x0111, $enChange, $hEdit) | Out-Null
            [WpfUiaNative]::SendMessage($hComboParent, 0x0111, $cbnEditChange, $hCombo) | Out-Null
            Log ("Export PDF notified EN_CHANGE to " + [WpfUiaNative]::ClassOf($hCombo) + " and CBN_EDITCHANGE to " + [WpfUiaNative]::ClassOf($hComboParent) + " editId=$editId comboId=$comboId")
            $back = [WpfUiaNative]::GetTextWm($hEdit)
            Log ("Export PDF WM_GETTEXT read-back: '" + $back + "'")
            if ($back -cne $pdfTarget) {
                Check $false "Export PDF filename read-back did not match target before Save (got '$back', want '$pdfTarget')"
            } else {
                Log 'Export PDF filename read-back matched target'
                [WpfUiaNative]::SendMessage($hSaveDlg, 0x0111, [IntPtr]1, $hSaveOk) | Out-Null
                $pdfDl = (Get-Date).AddSeconds(6)
                while (-not (Test-Path $pdfTarget) -and (Get-Date) -lt $pdfDl) { Start-Sleep -Milliseconds 200 }
                Log ("Export PDF dialog visible after IDOK: " + [WpfUiaNative]::IsWindowVisible($hSaveDlg))
            }
        }
        if (-not (Test-Path $pdfTarget)) {
            Log ("Export PDF windows after save attempts: " + (([WpfUiaNative]::ListProcessWindows($proc.Id)) -join ' || '))
            if ([WpfUiaNative]::IsWindowVisible($hSaveDlg)) {
                try { ShotWindow $saveDlg 'export-pdf-dialog-after-save.png' } catch { Log "WARN export dialog shot failed: $($_.Exception.Message)" }
                [WpfUiaNative]::PostMessage($hSaveDlg, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
                Start-Sleep -Milliseconds 400
            }
        }
    }
    $docs = [Environment]::GetFolderPath('MyDocuments')
    $stray = Join-Path $docs 'IPbind-CIDR-Reference.pdf'
    if ((Test-Path -LiteralPath $stray) -and ((Get-Item -LiteralPath $stray).LastWriteTime -ge $pdfTestStart)) {
        Log ("Export PDF stray default file removed: $stray " + (Get-Item -LiteralPath $stray).Length + ' bytes')
        Remove-Item -LiteralPath $stray -Force
    }
    $stEl = FindById $helpWin 'Help.ExportStatus' 2
    $stName = if ($stEl -ne $null) { $stEl.Current.Name } else { '(no Help.ExportStatus)' }
    Log "Export PDF Help.ExportStatus='$stName'"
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

    # 7. Part 1 live startup notices (missing-adapter notice + portable-fallback notice)
    # 7a. Missing-adapter notice via isolated portable copy with seeded .settings.ini
    $missDir = Join-Path $OutDir 'notice-missing'
    New-Item -ItemType Directory -Force $missDir | Out-Null
    $missExe = Join-Path $missDir 'IPbind-MissingNotice.exe'
    Copy-Item -Force $Exe $missExe
    $missIni = Join-Path $missDir 'IPbind-MissingNotice.settings.ini'
    $iniText = "; IPbind portable settings (2.3.167). Keep this file next to the exe.`r`n[adapter.txt]`r`nNonexistent-UIA-Adapter`r`nmac=AABBCCDDEEFF`r`ndesc=Test Missing NIC`r`n`r`n[update-check.txt]`r`nmanual`r`n"
    [IO.File]::WriteAllText($missIni, $iniText, (New-Object System.Text.UTF8Encoding($false)))
    $missProc = Start-Process -FilePath $missExe -ArgumentList '--skip-reminder --dark' -PassThru
    try {
        $missNotice = FindProcWindow $missProc.Id '*Adapter not connected*' 12
        if ($missNotice -eq $null) { Log ('MissingNotice open windows: ' + (([WpfUiaNative]::ListProcessWindows($missProc.Id)) -join ' || ')) }
        Check ($missNotice -ne $null) 'H3: Live missing-adapter NoticeDialogWindow appeared'
        if ($missNotice -ne $null) {
            $mTitle = FindById $missNotice 'Popup.Notice.Title' 3
            $mMsg   = FindById $missNotice 'Popup.Notice.Message' 3
            $mChk   = FindById $missNotice 'Popup.Notice.DontRemindCheck' 3
            Check ($mTitle -ne $null -and $mMsg -ne $null -and $mMsg.Current.Name -like '*Nonexistent-UIA-Adapter*' -and $mChk -ne $null) 'H3: Missing-adapter notice shows adapter name and DontRemind checkbox'
            InvokeEl (FindById $missNotice 'Popup.Notice.OkButton' 5)
            Start-Sleep -Milliseconds 300
        }
        $missMain = FindProcWindow $missProc.Id 'IPbind* v*' 10
        if ($missMain -ne $null) {
            $mApply = FindById $missMain 'Main.ApplyButton' 3
            Check ($mApply -ne $null -and -not $mApply.Current.IsEnabled) 'H3: Apply button is disabled when remembered adapter is missing'
        }
    } finally {
        if ($missProc -ne $null -and -not $missProc.HasExited) { try { $missProc.Kill(); $missProc.WaitForExit(3000) | Out-Null } catch { } }
        Remove-Item -Recurse -Force $missDir -ErrorAction SilentlyContinue
    }

    # 7b. Portable-fallback notice via read-only exe folder
    $roDir = Join-Path $OutDir 'notice-fallback-ro'
    New-Item -ItemType Directory -Force $roDir | Out-Null
    $roExe = Join-Path $roDir 'IPbind-FallbackNotice.exe'
    Copy-Item -Force $Exe $roExe
    $fbFlag = Join-Path (Join-Path (Join-Path $env:APPDATA 'IPbind Beta') 'portable-fallback') 'portable-fallback-notice.txt'
    $hadFbFlag = Test-Path $fbFlag
    if ($hadFbFlag) { Remove-Item -Force $fbFlag -ErrorAction SilentlyContinue }
    $roProc = $null
    try {
        & icacls $roDir /deny 'Users:(WD,AD,WEA,WA)' /deny 'Administrators:(WD,AD,WEA,WA)' /Q | Out-Null
        $roProc = Start-Process -FilePath $roExe -ArgumentList '--skip-reminder --dark' -PassThru
        $fbNotice = FindProcWindow $roProc.Id '*Portable settings fallback*' 12
        Check ($fbNotice -ne $null) 'H3: Live portable-fallback NoticeDialogWindow appeared for read-only exe folder'
        if ($fbNotice -ne $null) {
            $fbMsg = FindById $fbNotice 'Popup.Notice.Message' 3
            Check ($fbMsg -ne $null -and $fbMsg.Current.Name -like '*portable-fallback*') 'H3: Portable-fallback notice mentions isolated fallback path'
            InvokeEl (FindById $fbNotice 'Popup.Notice.OkButton' 5)
            Start-Sleep -Milliseconds 300
        }
    } finally {
        if ($roProc -ne $null -and -not $roProc.HasExited) { try { $roProc.Kill(); $roProc.WaitForExit(3000) | Out-Null } catch { } }
        & icacls $roDir /remove:d Users /remove:d Administrators /Q | Out-Null
        Remove-Item -Recurse -Force $roDir -ErrorAction SilentlyContinue
        if (-not $hadFbFlag -and (Test-Path $fbFlag)) { Remove-Item -Force $fbFlag -ErrorAction SilentlyContinue }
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
