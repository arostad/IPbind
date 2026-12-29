# Automated WPF UI Automation + real Test-LAN verification suite for IPbind Beta (2.3.167b+).
# Runs cleanly both locally on MateBookX and in CI (pass -SkipTestLan in CI).
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$TestAdapter = 'Test-LAN',
    [switch]$SkipTestLan
)

$ErrorActionPreference = 'Stop'
$env:IPBIND_SKIP_UPDATE_PING = '1'

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -ReferencedAssemblies UIAutomationClient, UIAutomationTypes @'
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

$proc = $null
try {
    $isAdmin = (New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    Log "Launching $Exe (IS_ADMIN=$isAdmin)"
    $proc = Start-Process -FilePath $Exe -PassThru

    # 0. DHCP Reminder popup on fresh portable launch
    $remWin = FindProcWindow $proc.Id '*Before you start*' 12
    Check ($remWin -ne $null) 'DHCP Reminder popup appeared on fresh launch'
    if ($remWin -ne $null) {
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
