# 2.3.163 (R6 self-test): the version gate refuses the same or a lower version,
# and unreadable published text. Called from beta.yml's build job and from
# build.yml so a PR cannot merge a copy that prints PASS and then fails the
# step. The last case is an expected failure of beta-version-gate.ps1; this
# script exits 0 only when every case matched, and non-zero otherwise.
# (The previous inline step ended on that expected-fail case, so GitHub's
# pwsh runner took $LASTEXITCODE 1 as the step result after printing PASS.)
$ErrorActionPreference = 'Stop'
$gate = Join-Path $PSScriptRoot 'beta-version-gate.ps1'
$cases = @(
  @('2.3.161b', '2.3.160', 1),
  @('2.3.161',  '2.3.161', 1),
  @('2.3.161b', '2.3.161', 1),
  @('2.3.161b', '2.3.162', 0),
  @('2.3.99',   '2.3.100', 0),
  @('garbage',  '2.3.162', 1)
)
foreach ($c in $cases) {
  & powershell -NoProfile -File $gate -Published $c[0] -Version $c[1] | Out-Null
  if ($LASTEXITCODE -ne $c[2]) {
    Write-Host "FAIL gate published=$($c[0]) version=$($c[1]) exit $LASTEXITCODE, want $($c[2])"
    exit 1
  }
}
Write-Host 'Beta version gate self-test PASS'
exit 0
