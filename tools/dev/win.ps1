param([int]$ProcId, [ValidateSet("min","restore")] [string]$Act)
Add-Type @"
using System; using System.Runtime.InteropServices;
public class WS { [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h, int c); }
"@
$h = (Get-Process -Id $ProcId).MainWindowHandle
if ($Act -eq "min") { [void][WS]::ShowWindowAsync($h, 6) } else { [void][WS]::ShowWindowAsync($h, 4) }
