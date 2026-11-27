# One test step: post keys to host/client, wait, screenshot both, show log tails and errors.
# Screenshots go to work\lab\<Tag>_h.png / <Tag>_c.png. Use with run2.ps1 (lab build in labgame\).
param([int]$HostId, [int]$ClientId, [string]$HKeys = "", [string]$CKeys = "", [int]$Wait = 1500, [string]$Tag = "s", [double]$Scale = 0.5)
$n = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$lab = Join-Path $n "work\lab"
New-Item -ItemType Directory -Force -Path $lab | Out-Null
if ($HKeys) { & "$PSScriptRoot\keys.ps1" -ProcId $HostId -Keys $HKeys }
if ($CKeys) { & "$PSScriptRoot\keys.ps1" -ProcId $ClientId -Keys $CKeys }
Start-Sleep -Milliseconds $Wait
foreach ($pair in @(@($HostId, "h"), @($ClientId, "c"))) {
  $p = Get-Process -Id $pair[0] -ErrorAction SilentlyContinue
  if ($p) { & "$PSScriptRoot\shot.ps1" -ProcId $pair[0] -Out "$lab\${Tag}_$($pair[1]).png" -Scale $Scale | Out-Null } else { "$($pair[1]) process $($pair[0]) is GONE" }
}
$saves = Join-Path $env:LOCALAPPDATA "PonyvaniaNetLab"   # the lab build's save folder holds the netplay logs
Get-Content "$saves\netplay_host.log" -Tail 2 -ErrorAction SilentlyContinue
Get-Content "$saves\netplay_join.log" -Tail 2 -ErrorAction SilentlyContinue
Select-String -Path "$lab\host_out.txt","$lab\join_out.txt" -Pattern "ERROR in|DESYNC" -ErrorAction SilentlyContinue | Select-Object -First 4 | ForEach-Object { $_.Line }
Select-String -Path "$saves\netplay_host.log","$saves\netplay_join.log" -Pattern "DESYNC|FAIL" -ErrorAction SilentlyContinue | Select-Object -First 2 | ForEach-Object { $_.Line }
