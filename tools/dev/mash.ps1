# Random input bot for one window: builds a random token string and sends it via keys.ps1.
param([int]$ProcId, [int]$Seconds = 60, [int]$Seed = 1, [switch]$Pause)
$r = New-Object System.Random $Seed
$moves = @("Right*{0}","Left*{0}","Right+X*{0}","Left+X*{0}","X","Z","Z","Z","Down+X","Up+Z","C","V","Space","S","D","Down*{0}","Right+Z*{0}","w{0}")
$tokens = @(); $t = 0
while ($t -lt $Seconds * 1000) {
  $m = $moves[$r.Next($moves.Count)]
  $ms = 150 + $r.Next(700)
  if ($m -like "*{0}*") { $tok = $m -f $ms; $t += $ms } else { $tok = $m; $t += 70 }
  $tokens += $tok; $t += 120
  if ($Pause -and $r.Next(40) -eq 0) { $tokens += "Enter w800 Down w200 Up w200 Enter w600"; $t += 2000 }
}
& "$PSScriptRoot\keys.ps1" -ProcId $ProcId -Keys ($tokens -join " ")
