<img src="assets/icon.png" width="72" alt="">

# StayDesk

**Keep one virtual desktop on your external display while you switch between the others on your laptop.**

Windows 11 switches virtual desktops on every screen at once. StayDesk makes your external display stay put.

- **Pick a desktop for the external display.** Its windows move there and stay there.
- **Unplug and nothing gets mixed up.** Those windows go back to their own virtual desktop. Plug in again and they return to where they were.
- **Switch without the slide animation**, by keyboard or touchpad swipe.
- **Bring a window with you** by holding Shift while you switch.

It works with the virtual desktops you already have, and Task View keeps working as usual.

> **Early version.** StayDesk has been used on one PC so far (Windows 11 build 26300, one external display). Reports from other setups are very welcome.

## Install

You need Windows 11 version 24H2 (build 26100) or later. To check yours, press Win+R and run `winver`.

There is nothing else to install: StayDesk builds with the C# compiler that is part of Windows.

1. On this page, choose **Code > Download ZIP** and extract it to a folder you want to keep, or clone the repository.
2. In that folder, run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\build.ps1
   ```

3. Double-click `StayDesk.exe`. A small blue monitor appears near the clock, possibly behind the **^** arrow.
4. Right-click it and choose which desktop your external display shows. **New desktop** makes a fresh one.
5. To have it always running, turn on **Start with Windows** in the same menu.

## Use

| To do this | Do this |
| --- | --- |
| Switch desktops on the laptop | Win+Ctrl+← / → |
| Bring the focused window along | Hold Shift while switching |
| Put a window on the external desktop | Drag it to the external display |
| Take a window off it | Drag it back; it joins the desktop you are on |
| Change which desktop is on the display | Right-click the tray icon |
| Stop and put everything back | Right-click the tray icon > Exit |

### Switch with a touchpad swipe

Windows always animates its own swipe. To switch instantly, have the swipe send a shortcut instead:

1. Open **Settings > Bluetooth & devices > Touchpad > Advanced gestures**. Names may differ slightly between Windows versions.
2. For the three- or four-finger **swipe left**, choose **Custom shortcut** and record Ctrl+Alt+Shift+→.
3. For **swipe right**, record Ctrl+Alt+Shift+←.

Swap the arrows if you prefer the opposite direction. Each swipe then moves one desktop, and works only while StayDesk is running.

### If you remap keys (PowerToys and similar)

Remapping tools can also change the shortcut a swipe sends, so StayDesk may receive something other than what you recorded. If a swipe does nothing:

1. Double-click the StayDesk icon to open its settings.
2. Choose **Add...** under **Previous desktop** or **Next desktop**.
3. Swipe. StayDesk saves the shortcut exactly as it arrives.

## Settings

Double-click the tray icon.

![StayDesk settings window](assets/settings.png)

You can add any shortcut that includes Win, Ctrl or Alt, or remove the ones you don't want. If you remove Win+Ctrl+← / →, Windows handles them again, with its animation.

If you use Shift to bring windows, pressing Ctrl+Alt+Shift+← / → on the keyboard brings the window too, because you are holding Shift. A swipe that sends the same shortcut does not.

Settings are stored in `%APPDATA%\StayDesk\settings.ini`. For a portable copy, put a `settings.ini` (it can be empty) next to `StayDesk.exe`.

## Good to know

- **One external display.** With several connected, StayDesk manages only one of them.
- **Desktop PCs:** with no built-in screen, your main display plays the part of the laptop.
- **Programs run as administrator** may not move, and shortcuts may not work while one is focused, unless StayDesk also runs as administrator.
- **The external display's desktop** still appears in Task View, but it is empty while its windows are on the display.
- **Windows updates can break it.** Windows has no official way to do this, so StayDesk uses undocumented parts of it. If it stops working after an update, please [open an issue](../../issues) with your build number.
- **Keyboard access.** To catch its shortcuts, StayDesk sees key presses, as any shortcut tool does. It compares them with your shortcuts and forgets them. It never stores or sends them, and it makes no network connections. The code is in [`src/Shortcuts.cs`](src/Shortcuts.cs).

If something goes wrong, look for `errors.log` next to `settings.ini`.

## Uninstall

Turn off **Start with Windows**, choose **Exit**, then delete the folder and `%APPDATA%\StayDesk`.

## How it works

Windows can show a window on all desktops. StayDesk pins the external display's windows this way, so switching leaves them in place, and remembers which desktop they belong to. When the display is unplugged, it unpins them and moves them back.

| File | What it does |
| --- | --- |
| `src/Engine.cs` | Decides which windows belong to the external display, and switches desktops |
| `src/VirtualDesktops.cs` | Talks to Windows' virtual desktops |
| `src/Shortcuts.cs` | Catches the shortcuts |
| `src/Displays.cs` | Tells the laptop screen from the external one |
| `src/Settings.cs`, `src/SettingsWindow.cs` | Settings |
| `src/Tray.cs` | Startup and the tray menu |

## Tests

```powershell
powershell -STA -ExecutionPolicy Bypass -File .\tests\test-engine.ps1
powershell -STA -ExecutionPolicy Bypass -File .\tests\test-shortcuts.ps1
```

Exit StayDesk first and leave the keyboard and mouse alone while they run. They switch your desktops and press keys for about 45 seconds in total, move only their own windows, and return to the desktop you started on. The engine test simulates plugging in a display, so you don't need one. It needs at least three virtual desktops.

## Credits

Made by [SasithIM](https://github.com/SasithIM) with [Claude](https://claude.com/claude-code), Anthropic's AI assistant, which wrote the code.

## License

[MIT](LICENSE)
