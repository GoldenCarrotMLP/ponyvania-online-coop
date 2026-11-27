# Post key presses to a game window without focusing it (does not touch the real keyboard).
# Tokens: "Z" tap | "Right*500" hold 500 ms | "w300" wait 300 ms | "Left+X" tap both together
param([int]$ProcId, [string]$Keys, [int]$Gap = 120, [int]$Tap = 70)
Add-Type @"
using System; using System.Runtime.InteropServices;
public class K {
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint c, uint t);
}
"@
$vk = @{ Left=0x25; Up=0x26; Right=0x27; Down=0x28; Enter=0x0D; Space=0x20; Esc=0x1B; Shift=0x10;
         Z=0x5A; X=0x58; C=0x43; V=0x56; S=0x53; D=0x44; A=0x41; W=0x57 }
$ext = @(0x25,0x26,0x27,0x28)
$h = (Get-Process -Id $ProcId).MainWindowHandle
function Send-Key([int]$code, [bool]$down) {
  $scan = [K]::MapVirtualKey($code, 0)
  $l = 1 -bor ($scan -shl 16)
  if ($ext -contains $code) { $l = $l -bor (1 -shl 24) }
  if ($down) { [void][K]::PostMessage($h, 0x100, [IntPtr]$code, [IntPtr]$l) }
  else { $l = $l -bor (1 -shl 30) -bor (1 -shl 31); [void][K]::PostMessage($h, 0x101, [IntPtr]$code, [IntPtr][long]$l) }
}
foreach ($t in ($Keys -split '\s+' | Where-Object { $_ })) {
  if ($t -match '^w(\d+)$') { Start-Sleep -Milliseconds ([int]$Matches[1]); continue }
  $hold = $Tap
  if ($t -match '^(.+)\*(\d+)$') { $t = $Matches[1]; $hold = [int]$Matches[2] }
  $codes = $t -split '\+' | ForEach-Object { $vk[$_] }
  foreach ($c in $codes) { Send-Key $c $true }
  Start-Sleep -Milliseconds $hold
  foreach ($c in $codes) { Send-Key $c $false }
  Start-Sleep -Milliseconds $Gap
}
