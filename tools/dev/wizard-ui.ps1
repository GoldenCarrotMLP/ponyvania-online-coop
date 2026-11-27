# Drive the wizard window without the mouse: click a button by its text, or type into the host address box.
#   wizard-ui.ps1 -ProcId <pid> -Click "Host game"
#   wizard-ui.ps1 -ProcId <pid> -Address "127.0.0.1"
#   wizard-ui.ps1 -ProcId <pid> -List
param([int]$ProcId, [string]$Click = "", [string]$Address = "", [switch]$List)
Add-Type @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class WUI {
  public delegate bool CB(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr p, CB cb, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(CB cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, string l);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  public static List<IntPtr> Top(uint pid) { var r = new List<IntPtr>(); EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) r.Add(h); return true; }, IntPtr.Zero); return r; }
  public static List<IntPtr> Kids(IntPtr top) { var r = new List<IntPtr>(); EnumChildWindows(top, (h, l) => { r.Add(h); return true; }, IntPtr.Zero); return r; }
  public static string Cls(IntPtr h) { var s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
  public static string Txt(IntPtr h) { var s = new StringBuilder(1024); GetWindowText(h, s, 1024); return s.ToString(); }
}
"@
$tops = [WUI]::Top([uint32]$ProcId)
if ($tops.Count -eq 0) { throw "no visible window for process $ProcId" }
$kids = foreach ($t in $tops) { [WUI]::Kids($t) }
if ($List) { foreach ($k in $kids) { "{0}  {1}  style=0x{2:X}  '{3}'" -f $k, [WUI]::Cls($k), [WUI]::GetWindowLong($k, -16), [WUI]::Txt($k) }; return }
if ($Click -ne "") {
  $b = $kids | Where-Object { [WUI]::Cls($_) -match "BUTTON" -and [WUI]::Txt($_) -eq $Click } | Select-Object -First 1
  if (-not $b) { throw "button '$Click' not found" }
  [void][WUI]::PostMessage($b, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)   # BM_CLICK
  "clicked '$Click'"
}
if ($Address -ne "") {
  # the host address box: the single-line, editable, empty-or-address edit that is not the numeric port box
  $edits = $kids | Where-Object { [WUI]::Cls($_) -match "EDIT" }
  $e = $edits | Where-Object { $s = [WUI]::GetWindowLong($_, -16); (($s -band 0x4) -eq 0) -and (($s -band 0x800) -eq 0) -and ([WUI]::Txt($_) -notmatch '^\d+$') } | Select-Object -First 1
  if (-not $e) { throw "address box not found" }
  [void][WUI]::SendMessage($e, 0x000C, [IntPtr]::Zero, $Address)   # WM_SETTEXT
  "address set to '$Address'"
}
