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
using System.Runtime.InteropServices;
public static class WpfUiaNative {
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
    public struct RECT { public int L, T, R, B; }
    public static void InvokeAsync(System.Windows.Automation.InvokePattern p) { System.Threading.Tasks.Task.Run(() => { try { p.Invoke(); } catch { } }); }
    public static void ToggleAsync(System.Windows.Automation.TogglePattern p) { System.Threading.Tasks.Task.Run(() => { try { p.Toggle(); } catch { } }); }
    public static void ClickPoint(int x, int y) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(60);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(40);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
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

function FindWindowByName([string]$pattern, [int]$timeoutSec = 15, $parent = $null) {
    $winCond = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)
    $end = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $end) {
        $wins = $AE::RootElement.FindAll($TS::Children, [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($w in $wins) {
            try {
                if ($w.Current.Name -like $pattern) { return $w }
            } catch { }
        }
        if ($parent -ne $null) {
            try {
                $cwins = $parent.FindAll($TS::Descendants, $winCond)
                foreach ($cw in $cwins) {
                    try {
                        if ($cw.Current.Name -like $pattern) { return $cw }
                    } catch { }
                }
            } catch { }
        }
        Start-Sleep -Milliseconds 200
    }
    return $null
}

function FindById($root, [string]$id, [int]$timeoutSec = 8) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id)
    $end = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $end) {
        try {
            $el = $root.FindFirst($TS::Descendants, $cond)
            if ($el -ne $null) { return $el }
        } catch { }
        Start-Sleep -Milliseconds 150
    }
    return $null
}

function InvokeEl($el) {
    $pat = $null
    if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) {
        $pat.Invoke()
        return
    }
    $r = $el.Current.BoundingRectangle
    [WpfUiaNative]::ClickPoint([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2))
}

function InvokeAsync($el) {
    $pat = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    [WpfUiaNative]::InvokeAsync($pat)
}

function ToggleAsync($el) {
    $pat = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    [WpfUiaNative]::ToggleAsync($pat)
}

function PressSpace($el, $win = $null) {
    if ($win -ne $null) {
        try { [WpfUiaNative]::SetForegroundWindow([IntPtr]$win.Current.NativeWindowHandle) | Out-Null; Start-Sleep -Milliseconds 120 } catch { }
    }
    $el.SetFocus()
    Start-Sleep -Milliseconds 80
    [System.Windows.Forms.SendKeys]::SendWait(' ')
}

function ClickEl($el, $win = $null, [bool]$leftEdge = $false) {
    if ($win -ne $null) {
        try { [WpfUiaNative]::SetForegroundWindow([IntPtr]$win.Current.NativeWindowHandle) | Out-Null; Start-Sleep -Milliseconds 120 } catch { }
    }
    $r = $el.Current.BoundingRectangle
    $x = if ($leftEdge) { [int]($r.X + 14) } else { [int]($r.X + $r.Width / 2) }
    $y = [int]($r.Y + $r.Height / 2)
    [WpfUiaNative]::ClickPoint($x, $y)
}

function ToggleEl($el, [bool]$wantOn) {
    $pat = $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $isOn = ($pat.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On)
    if ($isOn -ne $wantOn) { $pat.Toggle() }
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
    Log "Launching $Exe (IS_ADMIN=$((New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)))"
    $proc = Start-Process -FilePath $Exe -PassThru

    $main = FindWindowByName 'IPbind v*' 15
    Check ($main -ne $null) 'Main window loaded'
    if ($main -eq $null) { throw 'Main window did not appear' }

    # 1. Verify key main controls & adapter list populated
    $combo = FindById $main 'Main.AdapterCombo' 5
    Check ($combo -ne $null) 'Main.AdapterCombo found'
    $exp = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $exp.Expand()
    Start-Sleep -Milliseconds 250
    $items = $combo.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    Check ($items.Count -ge 1) "Adapter list populated ($($items.Count) item(s))"
    $exp.Collapse()
    Start-Sleep -Milliseconds 150

    # 2. Settings window: General, Gateway, Storage tabs + enable Gateway
    $btnSettings = FindById $main 'Main.SettingsButton' 5
    InvokeEl $btnSettings
    $settingsWin = FindWindowByName 'Settings - IPbind*' 10 $main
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

    $tabGateway.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 200
    $gwChk = FindById $settingsWin 'Settings.GatewayEnableCheck' 5
    ToggleEl $gwChk $true
    $gwAddr = FindById $settingsWin 'Settings.GatewayAddressText' 5
    SetVal $gwAddr '192.168.1.1'
    InvokeEl (FindById $settingsWin 'Settings.SaveButton' 5)
    Start-Sleep -Milliseconds 200
    ShotWindow $settingsWin 'real-settings-gateway.png'
    InvokeEl (FindById $settingsWin 'Settings.CloseButton' 5)
    Start-Sleep -Milliseconds 300

    # 3. Gateway status link on Main opens Settings directly to Gateway tab
    $gwLink = FindById $main 'Main.GatewayLink' 5
    Check ($gwLink -ne $null) 'Main.GatewayLink visible when gateway enabled'
    InvokeEl $gwLink
    $settingsWin2 = FindWindowByName 'Settings - IPbind*' 10 $main
    $tabGw2 = FindById $settingsWin2 'Settings.Tab.Gateway' 5
    $gwSel = $tabGw2.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
    Check $gwSel 'Gateway status link opened Settings directly to Gateway tab'
    # Turn Gateway back off so Test-LAN apply is clean
    ToggleEl (FindById $settingsWin2 'Settings.GatewayEnableCheck' 5) $false
    InvokeEl (FindById $settingsWin2 'Settings.SaveButton' 5)
    Start-Sleep -Milliseconds 150
    InvokeEl (FindById $settingsWin2 'Settings.CloseButton' 5)
    Start-Sleep -Milliseconds 300

    # 4. About window + Privacy Consent popup
    InvokeEl (FindById $main 'Main.AboutButton' 5)
    $aboutWin = FindWindowByName 'About IPbind*' 10 $main
    Check ($aboutWin -ne $null) 'About window opened'
    $chkLaunch = FindById $aboutWin 'About.LaunchUpdateCheck' 5
    ToggleAsync $chkLaunch
    $privWin = FindWindowByName '*privacy*' 8 $aboutWin
    Check ($privWin -ne $null) 'Privacy Consent popup appeared when enabling launch update check'
    if ($privWin -ne $null) {
        InvokeEl (FindById $privWin 'Popup.Privacy.CancelButton' 5)
        Start-Sleep -Milliseconds 250
    }
    InvokeEl (FindById $aboutWin 'About.CloseButton' 5)
    Start-Sleep -Milliseconds 250

    # 5. CIDR hyperlink -> Help window -> Export PDF
    $cidrLink = FindById $main 'Main.CidrHelpLink' 5
    Check ($cidrLink -ne $null) 'Main.CidrHelpLink found'
    InvokeAsync $cidrLink
    $helpWin = FindWindowByName 'Help - IPbind*' 10 $main
    Check ($helpWin -ne $null) 'Help window opened from CIDR link'
    $helpTitle = FindById $helpWin 'Help.TopicTitle' 5
    Check ($helpTitle -ne $null -and $helpTitle.Current.Name -like '*CIDR*') "Help opened to CIDR topic ($($helpTitle.Current.Name))"
    ShotWindow $helpWin 'real-help-cidr.png'

    $pdfTarget = Join-Path $OutDir 'uia-cidr.pdf'
    if (Test-Path $pdfTarget) { Remove-Item $pdfTarget -Force }
    InvokeAsync (FindById $helpWin 'Help.ExportPdfButton' 5)
    $saveDlg = FindWindowByName 'Export Help Topic to PDF' 10 $helpWin
    Check ($saveDlg -ne $null) 'Export PDF Save dialog opened'
    if ($saveDlg -ne $null) {
        $fileEdit = FindById $saveDlg '1001' 5
        if ($fileEdit -ne $null) {
            SetVal $fileEdit $pdfTarget
            Start-Sleep -Milliseconds 200
            $saveBtn = FindById $saveDlg '1' 5
            if ($saveBtn -ne $null) { InvokeEl $saveBtn }
            Start-Sleep -Milliseconds 600
        }
    }
    $pdfOk = (Test-Path $pdfTarget) -and ((Get-Item $pdfTarget).Length -gt 2000)
    if ($pdfOk) {
        $rawPdf = [IO.File]::ReadAllText($pdfTarget, [Text.Encoding]::ASCII)
        $pdfOk = $rawPdf.StartsWith('%PDF-1.4') -and $rawPdf.Contains('%%EOF') -and $rawPdf.Contains('255.255.255.0')
    }
    Check $pdfOk "Export PDF wrote valid PDF to $pdfTarget"
    InvokeEl (FindById $helpWin 'Help.CloseButton' 5)
    Start-Sleep -Milliseconds 250

    # 6. Real Test-LAN Apply + Return to DHCP
    if (-not $SkipTestLan) {
        $combo = FindById $main 'Main.AdapterCombo' 5
        $exp = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
        $exp.Expand()
        Start-Sleep -Milliseconds 250
        $items = $combo.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
        $picked = $false
        foreach ($it in $items) {
            Log "  Adapter item: $($it.Current.Name)"; if ($it.Current.Name -like "*$TestAdapter*") {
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

        InvokeAsync (FindById $main 'Main.ApplyButton' 5)
        $remWin = FindWindowByName '*Before you start*' 4 $main
        if ($remWin -ne $null) {
            Check $true 'DHCP Reminder popup appeared before Apply'
            $contBtn = FindById $remWin 'Popup.DhcpReminder.ContinueButton' 3
            if ($contBtn -ne $null) { InvokeEl $contBtn }
        }
        Start-Sleep -Seconds 5

        $ipsAfterApply = @(Get-NetIPAddress -InterfaceAlias $TestAdapter -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -ExpandProperty IPAddress)
        Log "Test-LAN IPv4 after Apply: $($ipsAfterApply -join ', ')"
        Check (($ipsAfterApply -contains '10.10.10.98') -and ($ipsAfterApply -contains '192.168.1.98')) 'Test-LAN has both 10.10.10.98 and 192.168.1.98 after Apply'
        ShotWindow $main 'real-main-after-apply.png'

        InvokeEl (FindById $main 'Main.ReturnToDhcpButton' 5)
        Start-Sleep -Seconds 4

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
        try { $proc.CloseMainWindow() | Out-Null; Start-Sleep -Milliseconds 500 } catch { }
        if (-not $proc.HasExited) { try { $proc.Kill() } catch { } }
    }
    Log "UIA_SUMMARY: $($script:passed) passed, $($script:failed) failed."
    Set-Content -Path $donePath -Value "passed=$($script:passed) failed=$($script:failed)" -Encoding UTF8
}
exit $(if ($script:failed -eq 0) { 0 } else { 1 })
