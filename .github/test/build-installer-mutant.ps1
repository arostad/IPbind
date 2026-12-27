# 2.3.157 (gilfoyle L2): builds a MUTANT installer from installer\IPbind.iss with
# the IPBIND_SKIP_UPDATE_PING (GetEnv) block removed, so the installer always
# writes the wizard's own update-check.txt ('auto'). The UI suite's
# 'installer-manual-mutant' run feeds it to the same installer-checkboxes.ps1
# check that the real installer passes and requires that check to FAIL with
# "installer saved update-check.txt = 'auto', want 'manual'".
# Fails (throws) if the block is not found, so a refactor of the .iss can't
# turn the mutant into a silent no-op. The output name deliberately does not
# match IPbind-Installer-v*-beta.exe, so suites that look for "the" Beta
# installer never pick it up. Run from the repo root.
param(
  [Parameter(Mandatory = $true)][string]$ExePath,
  [ValidateSet('prod', 'beta')][string]$Channel = 'beta',
  [string]$OutputDirectory = 'dist-mutant',
  # The real installer built from the same exe. The mutant must differ from it
  # (an earlier draft silently compiled the unmutated script).
  [string]$RealInstaller
)
$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
$iss = Join-Path $root 'installer\IPbind.iss'
$text = [IO.File]::ReadAllText($iss)
$pattern = "(?m)^[ \t]*if GetEnv\('IPBIND_SKIP_UPDATE_PING'\) = '1' then\r?\n[ \t]*begin\r?\n(?:[^\r\n]*\r?\n)*?[ \t]*end;\r?\n"
$m = [regex]::Matches($text, $pattern)
if ($m.Count -ne 1) { throw "mutant: expected exactly one IPBIND_SKIP_UPDATE_PING block in IPbind.iss, found $($m.Count)" }
$mutated = [regex]::Replace($text, $pattern, '')
if ($mutated -eq $text -or $mutated -match "GetEnv\('IPBIND_SKIP_UPDATE_PING'\)") { throw 'mutant: the GetEnv call is still present' }
$mutantIss = Join-Path $root 'installer\IPbind-mutant-no-skip-env.iss'
[IO.File]::WriteAllText($mutantIss, $mutated)
try {
  $out = Join-Path $root $OutputDirectory
  New-Item -ItemType Directory -Force $out | Out-Null
  & (Join-Path $root 'Build-Installer.ps1') -Channel $Channel -ExePath $ExePath -OutputDirectory $out -IssFile $mutantIss
  if ($LASTEXITCODE -ne 0) { throw "mutant installer build failed ($LASTEXITCODE)" }
} finally {
  Remove-Item -Force -ErrorAction SilentlyContinue $mutantIss
}
$built = @(Get-ChildItem $out -Filter 'IPbind-Installer-v*.exe')
if ($built.Count -ne 1) { throw "mutant: expected one installer in $out, found $($built.Count)" }
$final = Join-Path $out 'mutant-no-skip-env.exe'
Move-Item -Force $built[0].FullName $final
if ($RealInstaller) {
  $real = @(Get-ChildItem $RealInstaller)
  if ($real.Count -ne 1) { throw "mutant: expected one real installer for $RealInstaller, found $($real.Count)" }
  if ((Get-FileHash $final).Hash -eq (Get-FileHash $real[0].FullName).Hash) { throw 'mutant: the mutant installer is byte-identical to the real one (the mutation was not compiled)' }
}
Write-Host "mutant installer: $final"
