# Launch a host and a client of the lab game on this PC (both use -npnofocus so posted keys count).
# Prints "host=<pid> client=<pid>". Console output goes to work\lab\host_out.txt / join_out.txt.
param([int]$Delay = 0, [string]$Dir = "")
$n = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if ($Dir -eq "") { $Dir = Join-Path $n "labgame" }
$l = Join-Path $n "work\lab"
New-Item -ItemType Directory -Force -Path $l | Out-Null
# The game writes its netplay logs into its save folder (the lab build's is PonyvaniaNetLab).
$saves = Join-Path $env:LOCALAPPDATA "PonyvaniaNetLab"
Remove-Item "$saves\netplay_host.log","$saves\netplay_join.log" -ErrorAction SilentlyContinue
$extra = ""
if ($Delay -gt 0) { $extra = "-npdelay $Delay" }
$h = Start-Process "$Dir\Ponyvania.exe" -ArgumentList "-nphost 7777 $extra -npnofocus" -WorkingDirectory $Dir -PassThru -RedirectStandardOutput "$l\host_out.txt" -RedirectStandardError "$l\host_err.txt"
Start-Sleep 2
$c = Start-Process "$Dir\Ponyvania.exe" -ArgumentList "-npjoin 127.0.0.1:7777 -npnofocus" -WorkingDirectory $Dir -PassThru -RedirectStandardOutput "$l\join_out.txt" -RedirectStandardError "$l\join_err.txt"
"host=$($h.Id) client=$($c.Id)"
