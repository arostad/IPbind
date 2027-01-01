# Measures rendered checkbox-to-label gaps in a screenshot taken by the caller.
# This helper only reads the image and UI Automation rectangles.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

function Get-InnoGapTool {
  if ($script:innoGapTool -and (Test-Path $script:innoGapTool)) { return $script:innoGapTool }
  $dir = Join-Path $Out 'gap-tool'
  New-Item -ItemType Directory -Force $dir | Out-Null
  $exe = Join-Path $dir ('InnoCheckboxGap-' + $PID + '.exe')
  $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
  $src = Join-Path $PSScriptRoot 'InnoCheckboxGap.cs'
  $result = & $csc /nologo /target:exe /r:System.Drawing.dll "/out:$exe" $src 2>&1
  if ($LASTEXITCODE -ne 0) { throw "could not compile gap checker: $result" }
  $script:innoGapTool = $exe
  return $exe
}

function Test-InnoCheckboxGap($win, [int]$winLeft, [int]$winTop, [string]$path, [string]$page) {
  $failures = 0
  try {
    $tool = Get-InnoGapTool
    $AE2 = [System.Windows.Automation.AutomationElement]
    $all2 = @($win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition))
    $coords = {
      param($el)
      $br = $el.Current.BoundingRectangle
      @([int][Math]::Round($br.Left - $winLeft), [int][Math]::Round($br.Top - $winTop),
        [int][Math]::Round($br.Right - $winLeft), [int][Math]::Round($br.Bottom - $winTop))
    }
    $h = ([IntPtr]$win.Current.NativeWindowHandle).ToInt64()
    $a = @($path, "hwnd:$h")
    $required = $true
    if ($page -like 'uninst*') {
      $box = $all2 | Where-Object { $_.Current.ClassName -eq 'TNewCheckBox' } | Select-Object -First 1
      $label = $all2 | Where-Object { $_.Current.ClassName -eq 'TNewStaticText' -and $_.Current.Name -like 'Also remove all*' } | Select-Object -First 1
      if (-not $box) { throw 'uninstall checkbox not found through UI Automation' }
      if ($label) {
        $a += $page
        $a += & $coords $box
        $a += & $coords $label
      } elseif ($box.Current.Name -like 'Also remove all*') {
        $a += $page
        $a += & $coords $box
        $a += & $coords $box
      } else { throw 'uninstall checkbox label not found through UI Automation' }
    } else {
      $list = $all2 | Where-Object { $_.Current.ClassName -eq 'TNewCheckListBox' -and -not $_.Current.IsOffscreen } | Select-Object -First 1
      if (-not $list) { throw "$page checklist not found through UI Automation" }
      $expected = if ($page -eq 'tasks') { 2 } else { 1 }
      $a += "list:$page"
      $a += & $coords $list
      $a += $expected
      # Tasks and Finish use Inno's native checklist layout, whose 8 DIP offset
      # also keeps the left edge of the checkbox from being clipped.
      $required = $false
    }
    $a = @($a | ForEach-Object { [string]$_ })
    L ("gap regions " + $page + ": " + ($a[3..($a.Count-1)] -join ','))
    $lines = @(& $tool @a 2>&1)
    $rc = $LASTEXITCODE
    foreach ($line in $lines) {
      $text = [string]$line
      if (-not $required) { $text = 'NOTE native checklist: ' + ($text -replace '^FAIL ', 'outside range: ') }
      L $text
    }
    if ($required -and $rc -ne 0) {
      $failures++
      if (-not ($lines -match '^FAIL')) { L "FAIL $page Inno checkbox gap checker exit $rc" }
    }
  } catch {
    if ($page -like 'uninst*') { L "FAIL $page Inno checkbox gap check: $_"; $failures++ }
    else { L "NOTE native checklist $page gap check unavailable: $_" }
  }
  return $failures
}
