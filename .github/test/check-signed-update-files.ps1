# 2.3.163 (review M1): runs UpdateHelperHardeningTest against the REAL signed release files, named the way
# the updater stages them (<name>.<32 hex>.new), so the elevated update helper's own rules (SignatureProblem
# and CheckHelperArguments) are proven to accept what CI just signed before anything is uploaded.
# The test FAILS (never skips) when IPBIND_TEST_SIGNED_FILES is set and a file is missing or rejected.
# Used by the sign jobs of beta.yml and build.yml. Run from the repo root:
#   powershell -NoProfile -File .github\test\check-signed-update-files.ps1 -Channel beta -Exe <signed exe> -Installer <signed installer>
param(
  [Parameter(Mandatory = $true)][ValidateSet('beta', 'prod')][string]$Channel,
  [Parameter(Mandatory = $true)][string]$Exe,
  [Parameter(Mandatory = $true)][string]$Installer
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Set-Location $root
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }
foreach ($f in @($Exe, $Installer)) { if (-not (Test-Path $f)) { throw "Signed file missing: $f" } }
# Version.cs for this channel (Build-Exe.ps1 also writes .\IPbind.exe at the repo root; that unsigned
# build is never uploaded, the signed files live under .\release).
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build-Exe.ps1 -Channel $Channel
if ($LASTEXITCODE -ne 0) { throw 'Build-Exe.ps1 failed (needed for Version.cs)' }
$work = Join-Path $root 'scratch\signed-update-files'
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $work | Out-Null
$hex = [guid]::NewGuid().ToString('N')
$stagedExe = Join-Path $work "IPbind.exe.$hex.new"
$stagedInst = Join-Path $work ((Split-Path $Installer -Leaf) + ".$hex.new")
Copy-Item $Exe $stagedExe -Force
Copy-Item $Installer $stagedInst -Force
& $csc /nologo /warnaserror+ /target:exe "/out:$work\update-helper-signed-check.exe" /main:IPbindTest.UpdateHelperHardeningTest `
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Windows.Forms.dll `
  IPbind.cs Version.cs .github\test\UpdateHelperHardeningTest.cs .github\test\TestScratch.cs
if ($LASTEXITCODE -ne 0) { throw 'Update helper test compile failed' }
$env:IPBIND_TEST_SIGNED_FILES = "$stagedExe;$stagedInst"
& "$work\update-helper-signed-check.exe"
$code = $LASTEXITCODE
Remove-Item Env:\IPBIND_TEST_SIGNED_FILES -ErrorAction SilentlyContinue
if ($code -ne 0) { throw "The update helper's rules reject the signed release files (exit $code)" }
Write-Host 'PASS the update helper accepts the signed release files (signature, signer name, staged names)'
