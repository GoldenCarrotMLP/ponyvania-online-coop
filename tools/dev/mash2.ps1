# Random input on host and client at the same time for N seconds (host also opens/closes the pause menu).
param([int]$HostId, [int]$ClientId, [int]$Seconds = 60)
$d = $PSScriptRoot
$j1 = Start-Job -ScriptBlock { param($s,$p,$sec) & "$s\mash.ps1" -ProcId $p -Seconds $sec -Seed 11 -Pause } -ArgumentList $d,$HostId,$Seconds
$j2 = Start-Job -ScriptBlock { param($s,$p,$sec) & "$s\mash.ps1" -ProcId $p -Seconds $sec -Seed 22 } -ArgumentList $d,$ClientId,$Seconds
Wait-Job $j1,$j2 | Out-Null; Receive-Job $j1,$j2; Remove-Job $j1,$j2
