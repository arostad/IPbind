# Prod privacy guard (2.3.156; prod 2.3.166 update). Fails a prod build whose privacy wording
# differs from the locked prod baseline (.github/test/prod-privacy-baseline). Since prod 2.3.166
# the prod Worker counts country and region (Andy OK, Dec 27 2026), so the About note and
# the privacy text must say "country and region". The older wording that named the state and
# province is rejected, and so is wording that names only the country and Beta-only wording. Checks the real prod outputs:
#   1. the About privacy note of the built prod exe (AboutForm.PrivacyText)
#   2. the privacy text embedded in the prod exe (IPbind.privacy.txt resource)
#   3. the prod installer privacy page: installer/IPbind.iss preprocessed by
#      ISCC for Channel=prod, its InfoBefore settings and the file it names.
# Usage: powershell -NoProfile -File .github\test\check-prod-privacy.ps1 -Exe .\IPbind.exe
param(
  [Parameter(Mandatory = $true)][string]$Exe,
  [string]$Iss = '',
  [string]$Baseline = '',
  [string]$Iscc = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $Iss) { $Iss = Join-Path $root 'installer\IPbind.iss' }
if (-not $Baseline) { $Baseline = Join-Path $PSScriptRoot 'prod-privacy-baseline' }
$script:fails = 0
function Check([bool]$ok, [string]$what) {
  if ($ok) { Write-Host "PASS $what" } else { Write-Host "FAIL $what"; $script:fails++ }
}
$oldWords = '(?i)(\bprovinces?\b|state or province|state/province|only the country(?! and region)\b)'
$disclosure = 'country and region'
$betaOnly = '(?i)IPbind Beta'
function Hash([byte[]]$b) { ([Security.Cryptography.SHA256]::Create().ComputeHash($b) | ForEach-Object { $_.ToString('x2') }) -join '' }
function SameBytes([byte[]]$a, [byte[]]$b) { if ($a.Length -ne $b.Length) { return $false }; for ($i = 0; $i -lt $a.Length; $i++) { if ($a[$i] -ne $b[$i]) { return $false } }; return $true }
$utf8 = New-Object System.Text.UTF8Encoding($false)

$Exe = (Resolve-Path $Exe).Path
$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($Exe)
Check ($info.ProductName -eq 'IPbind') "exe is a prod build (ProductName '$($info.ProductName)')"

$basePrivacy = [IO.File]::ReadAllBytes((Join-Path $Baseline 'privacy.txt'))
$baseAbout = [IO.File]::ReadAllBytes((Join-Path $Baseline 'about.txt'))
$basePage = [IO.File]::ReadAllText((Join-Path $Baseline 'installer-page.txt')).Trim() -split "`r?`n"

# 1 + 2: load the prod exe (reflection only; nothing runs).
$asm = [Reflection.Assembly]::LoadFile($Exe)
$bf = [Reflection.BindingFlags]'Static,Public,NonPublic'
$isBeta = $asm.GetType('IPbind.BuildInfo', $true).GetField('IsBeta', $bf).GetValue($null)
Check (-not $isBeta) 'BuildInfo.IsBeta is false'
$aboutType = $asm.GetType('IPbind.AboutForm', $true)
$pt = $aboutType.GetMethod('PrivacyText', $bf)
if ($pt) { $about = [string]$pt.Invoke($null, @([bool]$isBeta)) }
else {
  # Builds before 2.3.153 (prod 2.3.148) have no PrivacyText; their About sets
  # privacyLabel.Text = PrivacyLine1 + "\r\n" + PrivacyLine2.
  $about = [string]$aboutType.GetField('PrivacyLine1', $bf).GetRawConstantValue() + "`r`n" + [string]$aboutType.GetField('PrivacyLine2', $bf).GetRawConstantValue()
  Write-Host 'NOTE no PrivacyText in this build (pre-2.3.153); using PrivacyLine1 + CRLF + PrivacyLine2'
}
$aboutBytes = $utf8.GetBytes($about)
Check (SameBytes $aboutBytes $baseAbout) "About privacy note matches prod baseline (sha256 $(Hash $aboutBytes))"
Check ($about -notmatch $oldWords) 'About privacy note has no older wording that leaves out the region'
Check ($about.Contains($disclosure)) 'About privacy note says country and region'
Check ($about -notmatch $betaOnly) 'About privacy note has no Beta-only wording'
$rs = $asm.GetManifestResourceStream('IPbind.privacy.txt')
Check ($rs -ne $null) 'exe embeds IPbind.privacy.txt'
if ($rs) {
  $ms = New-Object IO.MemoryStream; $rs.CopyTo($ms); $res = $ms.ToArray(); $rs.Dispose()
  Check (SameBytes $res $basePrivacy) "in-app privacy dialog text matches prod baseline (sha256 $(Hash $res))"
  $resText = $utf8.GetString($res)
  Check ($resText -notmatch $oldWords) 'in-app privacy dialog text has no older wording that leaves out the region'
  Check ($resText.Contains($disclosure)) 'in-app privacy dialog text says country and region'
  Check ($resText -notmatch $betaOnly) 'in-app privacy dialog text has no Beta-only wording'
}

# 3: the installer privacy page, as ISCC sees it for the prod channel.
if (-not $Iscc) {
  foreach ($c in @((Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'), (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'), (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'))) {
    if (Test-Path $c) { $Iscc = $c; break }
  }
}
if (-not $Iscc -or -not (Test-Path $Iscc)) { Check $false 'ISCC.exe found (needed to preprocess the prod installer script)' }
else {
  $issDir = Split-Path -Parent (Resolve-Path $Iss).Path
  $tag = [guid]::NewGuid().ToString('N').Substring(0, 8)
  $wrap = Join-Path $issDir "_privacy-guard-$tag.iss"
  $pp = Join-Path $issDir "_privacy-guard-$tag.out.iss"
  . (Join-Path $PSScriptRoot 'TestScratch.ps1')
  $outDir = New-IPbindScratchDir -Name 'privacy-guard'
  try {
    Set-Content -Path $wrap -Encoding ASCII -Value @(
      "#include `"$(Split-Path -Leaf $Iss)`"",
      "#expr SaveToFile(AddBackslash(SourcePath) + `"$(Split-Path -Leaf $pp)`")")
    $null = & $Iscc '/O-' '/Q' "/DAppVersion=0.0.0" "/DAppDisplayVersion=0.0.0" "/DExePath=$Exe" "/DOutputDir=$outDir" '/DChannel=prod' $wrap 2>&1
    Check (Test-Path $pp) 'ISCC preprocessed installer/IPbind.iss for Channel=prod'
    if (Test-Path $pp) {
      $lines = Get-Content $pp
      $page = @()
      foreach ($k in 'InfoBeforeFile', 'WizardInfoBefore', 'InfoBeforeLabel') {
        $m = @($lines | Where-Object { $_ -match "^\s*$k\s*=" })
        Check ($m.Count -eq 1) "prod installer script sets $k once (found $($m.Count))"
        if ($m.Count -ge 1) { $page += ($m[0].Trim() -replace '\s*=\s*', '=') }
      }
      Check ((($page -join "`n") -ceq ($basePage -join "`n"))) "prod installer privacy page settings match baseline ($($page -join ' | '))"
      Check ((($page -join ' ') -notmatch $oldWords)) 'prod installer page labels have no older wording that leaves out the region'
      $f = ($page | Where-Object { $_ -like 'InfoBeforeFile=*' }) -replace '^InfoBeforeFile=', ''
      if ($f) {
        $pageFile = Join-Path $issDir $f
        $pageBytes = [IO.File]::ReadAllBytes($pageFile)
        Check (SameBytes $pageBytes $basePrivacy) "prod installer privacy page text ($f) matches prod baseline (sha256 $(Hash $pageBytes))"
        $pageText = $utf8.GetString($pageBytes)
        Check ($pageText -notmatch $oldWords) 'prod installer privacy page text has no older wording that leaves out the region'
        Check ($pageText.Contains($disclosure)) 'prod installer privacy page text says country and region'
        Check ($pageText -notmatch $betaOnly) 'prod installer privacy page text has no Beta-only wording'
      }
    }
  } finally {
    Remove-Item -Force -ErrorAction SilentlyContinue $wrap, $pp
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $outDir
  }
}
if ($script:fails -gt 0) { Write-Host "PROD PRIVACY GUARD: FAIL ($script:fails)"; exit 1 }
Write-Host 'PROD PRIVACY GUARD: PASS'
exit 0
