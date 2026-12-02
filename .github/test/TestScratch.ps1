# Shared scratch root for test harnesses.
# MateBookX: C:\dev\IPbind\scratch. CI / elsewhere: <repo>/scratch.
# Override: -ScratchRoot or $env:IPBIND_TEST_SCRATCH.
function Get-IPbindScratchRoot {
  param([string]$ScratchRoot)
  if ($ScratchRoot) { return [IO.Path]::GetFullPath($ScratchRoot) }
  if ($env:IPBIND_TEST_SCRATCH) { return [IO.Path]::GetFullPath($env:IPBIND_TEST_SCRATCH) }
  if (Test-Path 'C:\dev\IPbind') { return 'C:\dev\IPbind\scratch' }
  $repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
  return (Join-Path $repo 'scratch')
}

function New-IPbindScratchDir {
  param(
    [Parameter(Mandatory = $true)][string]$Name,
    [string]$ScratchRoot
  )
  $root = Get-IPbindScratchRoot -ScratchRoot $ScratchRoot
  $dir = Join-Path $root ($Name + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
  New-Item -ItemType Directory -Force $dir | Out-Null
  return $dir
}
