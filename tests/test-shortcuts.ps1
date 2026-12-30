# Presses real shortcuts against the app's own shortcut and switching code, built without the
# tray and with temporary settings. Exit StayDesk first. Moves only its own test window and
# returns to the desktop you were on. Takes about 30 seconds.
#
# Uses the right-hand modifier keys, which key remappers usually leave alone.
param([string]$Screenshot) # optional: also saves a picture of the settings window here
$ErrorActionPreference = 'Stop'
$src = "$PSScriptRoot\..\src"
$tmp = Join-Path $env:TEMP ("staydesk-test-" + [Guid]::NewGuid()); [void](New-Item -ItemType Directory $tmp)
Set-Content "$tmp\Harness.cs" @'
using System; using System.Drawing; using System.IO; using System.Windows.Forms;
namespace StayDesk { static class Harness { [STAThread] static void Main(string[] a) {
  Shortcuts.TestTag = 0x7E58; // real physical keys cannot be simulated
  Shortcuts.RenewMs = 1000; // renew the hook constantly, to show it loses nothing
  Application.EnableVisualStyles();
  var set = new Settings(a[0]); var e = new Engine(new VirtualDesktops(), set); var ui = new WindowsFormsSynchronizationContext();
  var keys = new Shortcuts(set, (d, b) => ui.Post(_ => e.SwitchBy(d, b), null), e.Log);
  if (a[1] == "capture") keys.Capture(c => { if (c != null) set.AddShortcut(false, c); set.Save(); });
  if (a[1] == "window") {
    var w = new SettingsWindow(set, keys); w.Show(); Application.DoEvents();
    using (var b = new Bitmap(w.Width, w.Height)) { w.DrawToBitmap(b, new Rectangle(Point.Empty, w.Size)); b.Save(a[2]); }
    return;
  }
  var t = new Timer { Interval = 60000 }; t.Tick += (s, x) => Application.ExitThread(); t.Start(); Application.Run(); } } }
'@ -Encoding utf8
$files = 'VirtualDesktops', 'Engine', 'Settings', 'Shortcuts', 'SettingsWindow' | ForEach-Object { "$src\$_.cs" }
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe "/out:$tmp\Harness.exe" $files "$tmp\Harness.cs"
if ($LASTEXITCODE) { exit 1 }
Add-Type -Path "$src\VirtualDesktops.cs", "$src\Engine.cs", "$src\Settings.cs" -ReferencedAssemblies System.Drawing, System.Core, System.Windows.Forms
Add-Type -ReferencedAssemblies System.Drawing, System.Windows.Forms @'
using System; using System.Drawing; using System.Runtime.InteropServices; using System.Threading; using System.Windows.Forms;
public static class T {
  [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);
  static Form form;
  public static IntPtr Open() {
    IntPtr h = IntPtr.Zero; var ready = new ManualResetEvent(false);
    var t = new Thread(() => { form = new Form { Text = "StayDesk test", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(150, 150, 400, 250) }; form.Show(); h = form.Handle; ready.Set(); Application.Run(form); });
    t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start(); ready.WaitOne(); return h;
  }
  public static void Close() { form.Invoke((Action)form.Close); }
  static uint Ext(byte k) { return k == 0x25 || k == 0x27 || k == 0x5B || k == 0x5C || k == 0xA1 || k == 0xA3 || k == 0xA5 ? 1u : 0u; }
  // held: a key the user "physically" holds meanwhile, or 0.
  public static void Press(byte[] keys, byte held) {
    var tag = (UIntPtr)0x7E58;
    if (held != 0) { keybd_event(held, 0, Ext(held), tag); Thread.Sleep(40); }
    foreach (byte k in keys) keybd_event(k, 0, Ext(k), UIntPtr.Zero);
    for (int i = keys.Length - 1; i >= 0; i--) keybd_event(keys[i], 0, Ext(keys[i]) | 2, UIntPtr.Zero);
    if (held != 0) { Thread.Sleep(40); keybd_event(held, 0, Ext(held) | 2, tag); }
  }
}
'@
$WIN = 0x5C; $CTRL = 0xA3; $ALT = 0xA5; $RSHIFT = 0xA1; $LSHIFT = 0xA0; $LEFT = 0x25; $RIGHT = 0x27; $F9 = 0x78
$script:fail = 0; $script:app = $null
function Check($name, $ok) { if ($ok) { "PASS  $name" } else { "FAIL  $name (screen on $($ids.IndexOf($vd.Current())), window on $($ids.IndexOf($vd.DesktopOf($w))))"; $script:fail++ } }
function Settle($id) { $calm = 0; foreach ($n in 1..60) { if ($vd.Current() -eq $id) { $calm++ } else { $calm = 0; $vd.SwitchTo($id) }; if ($calm -ge 5) { return }; Start-Sleep -Milliseconds 50 }; throw 'could not settle' }
# Starts from desktop A with the test window there and focused, then presses.
function From-A($keys, $held = 0) {
  Settle $A; [void]$vd.Unpin($w); [void]$vd.Move($w, $A)
  [StayDesk.Native]::TapUnusedKey(); [StayDesk.Native]::Focus($w); Start-Sleep -Milliseconds 200
  [T]::Press([byte[]]$keys, $held); Start-Sleep -Milliseconds 500
}
function At($screen, $window) { $vd.Current() -eq $screen -and $vd.DesktopOf($w) -eq $window }
function Focused { [StayDesk.Native]::FocusedWindow() -eq $w }
function Stop-App { if ($script:app -and -not $script:app.HasExited) { Stop-Process -Id $script:app.Id -Confirm:$false; $script:app.WaitForExit() } }
function Start-App($mode = 'run') { Stop-App; $script:app = Start-Process "$tmp\Harness.exe" "`"$tmp`" $mode" -PassThru; Start-Sleep -Milliseconds 1200 }

$vd = New-Object StayDesk.VirtualDesktops; $start = $vd.Current(); $ids = $vd.GetIds()
if ($ids.Count -lt 2) { 'Needs at least two virtual desktops'; exit 1 }
$A = $ids[0]; $B = $ids[1]; $end = $ids[$ids.Count - 1]
$w = [T]::Open(); Start-Sleep -Milliseconds 300
try {
  Start-App
  From-A @($WIN, $CTRL, $RIGHT); Check 'defaults: Win+Ctrl+Right goes to the next desktop' (At $B $A)
  [T]::Press([byte[]]@($WIN, $CTRL, $LEFT), 0); Start-Sleep -Milliseconds 500; Check 'defaults: Win+Ctrl+Left goes back' (At $A $A)
  From-A @($CTRL, $ALT, $RSHIFT, $RIGHT); Check 'defaults: swipe shortcut Ctrl+Alt+Shift+Right switches, window stays' (At $B $A)
  From-A @($CTRL, $ALT, $RSHIFT, $RIGHT) $LSHIFT; Check 'defaults: swipe while holding Shift brings the window, focused' ((At $B $B) -and (Focused))
  From-A @($WIN, $CTRL, $RIGHT) $LSHIFT; Check 'defaults: Win+Ctrl+Right while holding Shift brings the window' ((At $B $B) -and (Focused))
  From-A @($WIN, $CTRL, $LEFT) $LSHIFT; Check 'at the first desktop nothing moves' (At $A $A)
  From-A @($WIN, $ALT, $RSHIFT, $RIGHT); Check 'a shortcut that is not configured does nothing' (At $A $A)
  Settle $A; [void]$vd.Pin($w); [StayDesk.Native]::TapUnusedKey(); [StayDesk.Native]::Focus($w); Start-Sleep -Milliseconds 200
  [T]::Press([byte[]]@($WIN, $CTRL, $RIGHT), $LSHIFT); Start-Sleep -Milliseconds 500
  Check 'a pinned (external display) window is not brought along' ($vd.Current() -eq $B -and $vd.IsPinned($w))

  Start-App 'capture'
  From-A @($WIN, $ALT, $RSHIFT, $RIGHT); Check 'recording a shortcut does not switch' (At $A $A)
  Check 'the recorded shortcut is saved as it arrived' ((Get-Content "$tmp\settings.ini") -match '^SwitchRight = .*Win\+Alt\+Shift\+Right')
  From-A @($WIN, $ALT, $RSHIFT, $RIGHT); Check 'the recorded shortcut works straight away' (At $B $A)
  Start-App
  From-A @($WIN, $ALT, $RSHIFT, $RIGHT); Check 'and still works after a restart' (At $B $A)

  Stop-App
  Set-Content "$tmp\settings.ini" 'SwitchRight = nonsense, Shift+A, ctrl + alt + f9', 'BringWindowKey = Alt', 'WrapAround = maybe', 'Desktop = broken'
  $s = New-Object StayDesk.Settings $tmp
  Check 'hand-edited file: bad entries are ignored, good ones kept' ("$($s.Right)" -eq 'Ctrl+Alt+F9' -and $s.Left.Count -eq 2 -and "$($s.BringKey)" -eq 'Alt' -and -not $s.WrapAround -and $s.Desktop -eq [Guid]::Empty)
  Start-App
  From-A @($CTRL, $ALT, $F9); Check 'a key other than the arrows can be used' (At $B $A)
  Set-Content "$tmp\settings.ini" 'BringWindowKey = None'
  Start-App
  From-A @($WIN, $CTRL, $RIGHT) $LSHIFT; Check 'bringing windows can be turned off' ($vd.DesktopOf($w) -eq $A)

  if ($Screenshot) {
    Stop-App; Remove-Item "$tmp\settings.ini"
    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Screenshot)
    Start-Process "$tmp\Harness.exe" "`"$tmp`" window `"$path`"" -Wait
  }
  if (Test-Path "$tmp\errors.log") { Get-Content "$tmp\errors.log"; $script:fail++ }
}
finally {
  Stop-App; $vd.SwitchTo($start); [T]::Close(); Start-Sleep -Milliseconds 300; Remove-Item -Recurse -Force $tmp
}
"$script:fail failed"; exit $script:fail
