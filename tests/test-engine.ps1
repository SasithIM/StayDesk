# Drives the real engine with test windows only. The left half of the screen plays the laptop,
# the right half plays the external display. Switches desktops briefly, then switches back.
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSScriptRoot\..\src\VirtualDesktops.cs", "$PSScriptRoot\..\src\Engine.cs", "$PSScriptRoot\..\src\Settings.cs" -ReferencedAssemblies System.Drawing, System.Core, System.Windows.Forms
Add-Type -AssemblyName System.Windows.Forms
$script:fail = 0
function Check($name, $ok) { if ($ok) { "PASS  $name" } else { "FAIL  $name"; $script:fail++ } }
function Pump($ms) { $t = [DateTime]::Now.AddMilliseconds($ms); while ([DateTime]::Now -lt $t) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 20 } }
function Ticks($n) { 1..$n | ForEach-Object { $engine.Tick(); Pump 120 } }
function New-TestWindow($text, $x) {
  $f = New-Object Windows.Forms.Form; $f.Text = $text; $f.StartPosition = 'Manual'
  $f.SetBounds($x, 100, 320, 200); $f.Show(); Pump 300; $f
}
function OnExternal($f) { $ext.Contains([Drawing.Point]::new($f.Left + $f.Width / 2, $f.Top + $f.Height / 2)) }

$s = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$lap = [Drawing.Rectangle]::new(0, 0, $s.Width / 2, $s.Height)
$ext = [Drawing.Rectangle]::new($s.Width / 2, 0, $s.Width / 2, $s.Height)
$plugged = [StayDesk.Layout]::new($lap, $ext); $unplugged = [StayDesk.Layout]::new($lap, [Drawing.Rectangle]::Empty)
$script:layout = $unplugged

$dir = Join-Path $env:TEMP ("staydesk-test-" + [Guid]::NewGuid()); [void](New-Item -ItemType Directory $dir)
$vd = New-Object StayDesk.VirtualDesktops
$start = $vd.Current(); $ids = $vd.GetIds(); $i = $ids.IndexOf($start)
$others = @($ids | Where-Object { $_ -ne $start }); $D = $others[0]; $E = $others[1]
$forms = @()
try {
  $set = New-Object StayDesk.Settings $dir
  $engine = New-Object StayDesk.Engine($vd, $set)
  $engine.OnlyPid = $PID; $engine.SettleMs = 200; $engine.GetLayout = [Func[StayDesk.Layout]] { $script:layout }

  $a = New-TestWindow 'A on D' 50; $b = New-TestWindow 'B on laptop' 80; $c = New-TestWindow 'C on E' 60; $m = New-TestWindow 'M minimized on D' 40
  $forms = $a, $b, $c, $m
  $m.WindowState = 'Minimized'; Pump 300
  [void]$vd.Move($a.Handle, $D); [void]$vd.Move($m.Handle, $D); [void]$vd.Move($c.Handle, $E); Pump 300
  $aLeft = $a.Left

  $engine.Assign($D); Ticks 5
  Check 'unplugged: nothing happens' (-not $engine.Docked -and $vd.DesktopOf($a.Handle) -eq $D)

  $script:layout = $plugged; Ticks 6
  Check 'plug in: assigned window moves to external and is pinned' ((OnExternal $a) -and $vd.IsPinned($a.Handle))
  Check 'plug in: minimized window is pinned and stays minimized' ($vd.IsPinned($m.Handle) -and $m.WindowState -eq 'Minimized')
  Check 'plug in: laptop windows untouched' (-not $vd.IsPinned($b.Handle) -and -not (OnExternal $b) -and $vd.DesktopOf($c.Handle) -eq $E)

  $vd.SwitchTo($E); Pump 500
  $public = $vd.Current() -eq $E -and $vd.IsPinned($a.Handle) -and (OnExternal $a) -and $vd.DesktopOf($b.Handle) -eq $start
  $vd.SwitchTo($start); Pump 500
  Check 'switching laptop desktop leaves the external window in place' $public

  # Walk across every desktop: the one on the external display must be stepped over.
  $vd.SwitchTo($(if ($ids[0] -eq $D) { $ids[1] } else { $ids[0] })); Pump 200
  $walk = @($vd.Current()); 1..$ids.Count | ForEach-Object { $engine.SwitchBy(1, $false); Pump 150; $walk += $vd.Current() }
  $visited = @($walk | Select-Object -Unique)
  $set.WrapAround = $true
  $first = @($ids | Where-Object { $_ -ne $D })[0]; $last = @($ids | Where-Object { $_ -ne $D })[-1]
  $vd.SwitchTo($last); Pump 200; $engine.SwitchBy(1, $false); Pump 150; $wrapped = $vd.Current() -eq $first
  $engine.SwitchBy(-1, $false); Pump 150; $wrapped = $wrapped -and $vd.Current() -eq $last
  $set.WrapAround = $false
  $vd.SwitchTo($start); Pump 300
  Check 'wrap around goes from the last desktop to the first and back' $wrapped
  Check 'instant switching visits every desktop except the external one' (($visited -join ',') -eq (@($ids | Where-Object { $_ -ne $D }) -join ','))

  $b.Left = $ext.Left + 50; Ticks 4
  Check 'window dragged to external gets pinned' $vd.IsPinned($b.Handle)
  $b.Left = 80; Ticks 5
  Check 'window dragged back joins the current laptop desktop' (-not $vd.IsPinned($b.Handle) -and $vd.DesktopOf($b.Handle) -eq $start)
  $b.Left = $ext.Left + 50; Ticks 4
  $a.WindowState = 'Normal'; $a.Left = $ext.Left + 200; Ticks 2; $aExt = $a.Left

  # Unplug the way Windows does it: windows are thrown onto the laptop and minimized.
  $script:layout = $unplugged; $a.Left = 5; $a.WindowState = 'Minimized'; $b.Left = 5; Ticks 6
  Check 'unplug: windows return to their own desktop, unpinned' ((-not $vd.IsPinned($a.Handle)) -and $vd.DesktopOf($a.Handle) -eq $D -and $vd.DesktopOf($b.Handle) -eq $D -and $vd.DesktopOf($m.Handle) -eq $D)
  Check 'unplug: original laptop position restored, not minimized' ($a.Left -eq $aLeft -and $a.WindowState -eq 'Normal')
  Check 'unplug: laptop desktop did not change' ($vd.Current() -eq $start)

  $script:layout = $plugged; Ticks 6
  Check 'replug: window returns to its place on the external' ($vd.IsPinned($a.Handle) -and $a.Left -eq $aExt)

  $engine.Assign($E); Ticks 4
  Check 'change desktop: old windows go home' ($vd.DesktopOf($a.Handle) -eq $D -and -not (OnExternal $a))
  Check 'change desktop: new windows show on external' ($vd.IsPinned($c.Handle) -and (OnExternal $c))

  # Simulated crash: a second engine starts from the files the first one left.
  $engine = New-Object StayDesk.Engine($vd, (New-Object StayDesk.Settings $dir)); Pump 200
  Check 'after a crash: leftover pins are cleaned up' (-not $vd.IsPinned($c.Handle) -and $vd.DesktopOf($c.Handle) -eq $E)

  $engine.OnlyPid = $PID; $engine.SettleMs = 200; $engine.GetLayout = [Func[StayDesk.Layout]] { $script:layout }
  $engine.Assign($start); Ticks 5
  Check 'assigning the desktop you are on moves the laptop to another one' ($vd.Current() -ne $start -and $engine.Docked)
  $engine.Undock($unplugged)
  if (Test-Path "$dir\errors.log") { Get-Content "$dir\errors.log"; $script:fail++ }
}
finally {
  $vd.SwitchTo($start)
  $forms | ForEach-Object { $_.Close() }
  Remove-Item -Recurse -Force $dir
}
Check 'your desktops are as they were' (($vd.GetIds() -join ",") -eq ($ids -join ",") -and $vd.Current() -eq $start)
"$script:fail failed"; exit $script:fail



