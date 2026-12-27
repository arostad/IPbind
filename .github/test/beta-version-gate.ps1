# 2.3.163 (R6): the Beta version being published must be HIGHER than the one on the
# beta release (never the same, never lower). Used by beta.yml's sign job and
# self-tested in its build job. Published text may carry the b (2.3.153+) or not.
param([Parameter(Mandatory = $true)][string]$Published, [Parameter(Mandatory = $true)][string]$Version)
$p = $Published.Trim(); if ($p -match 'b$') { $p = $p.Substring(0, $p.Length - 1) }
$v = $Version.Trim(); if ($v -match 'b$') { $v = $v.Substring(0, $v.Length - 1) }
[version]$pv = $null; [version]$vv = $null
if (-not [version]::TryParse($p, [ref]$pv)) { Write-Host "::error::published beta version '$Published' is not a version"; exit 1 }
if (-not [version]::TryParse($v, [ref]$vv)) { Write-Host "::error::new beta version '$Version' is not a version"; exit 1 }
if ($vv -le $pv) { Write-Host "::error::Beta $v must be higher than the published $p. Bump the version; never republish or go back."; exit 1 }
Write-Host "Beta $v is higher than the published $p"
exit 0
