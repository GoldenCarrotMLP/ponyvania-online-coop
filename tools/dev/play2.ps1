# Send two key sequences to host and client at the same time.
param([int]$HostId, [int]$ClientId, [string]$HKeys, [string]$CKeys)
$d = $PSScriptRoot
$j1 = Start-Job -ScriptBlock { param($s,$p,$k) & "$s\keys.ps1" -ProcId $p -Keys $k } -ArgumentList $d,$HostId,$HKeys
$j2 = Start-Job -ScriptBlock { param($s,$p,$k) & "$s\keys.ps1" -ProcId $p -Keys $k } -ArgumentList $d,$ClientId,$CKeys
Wait-Job $j1,$j2 | Out-Null
Receive-Job $j1,$j2
Remove-Job $j1,$j2
