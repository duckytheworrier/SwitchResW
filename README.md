# SwitchResW: Windows resolution switcher with DPI scaling

A tiny Windows system tray app to **switch screen resolution, refresh rate and DPI scaling with one click**, without opening Windows Settings.

Most resolution switchers change only the resolution and refresh rate. In SwitchResW one preset sets **resolution, refresh rate and scale together**, so going from 3200x2000 at 150% to 1920x1200 at 100% is a single click.

![SwitchResW flyout with presets, resolution, refresh rate, scale and rotation controls](docs/menu.png)

## Why

- You want to **change resolution without opening Settings**, for example drop to a lower resolution for a screen share, a game or a recording, then go back.
- You want to **switch scaling from 150% to 100%** (or any other step) at the same time as the resolution, so text stays readable.
- You want a small, free, open-source tool in the tray: a tiny exe, no installer and no dependencies.

Works on Windows 10 and 11, on the primary display or any other monitor.

## Download

**[Download the latest release](https://github.com/duckytheworrier/SwitchResW/releases/latest)**: get `SwitchResW-vX.Y.exe` (about 70 KB) from the Assets list.

All versions and checksums are on the [Releases page](https://github.com/duckytheworrier/SwitchResW/releases).

1. Download `SwitchResW-vX.Y.exe` and put it in a folder you'll keep, for example `C:\Tools\SwitchResW`. You can rename it.
2. Double-click it. A blue icon showing your current scale appears in the system tray (click `^` if it is hidden, and drag it out to keep it visible).
3. Click the icon and choose a preset.
4. Optional: tick **Start with Windows** in the menu.

Nothing to install: it uses the .NET Framework that ships with Windows.

> **SmartScreen warning:** the exe is not code-signed, so Windows may show "Windows protected your PC" the first time. Click **More info**, then **Run anyway**. The full source is in this repo, and you can build it yourself (see below).

## Features

- **Flyout instead of a menu:** click the tray icon (left or right) to open a flyout that follows the Windows light or dark theme. Mouse, wheel and keyboard (arrows, Enter, Esc) all work.
- **Three preset slots, side by side:** click a tile to apply resolution, refresh rate and scale together. The active one is outlined. Click the pencil (or right-click a tile) to edit it, or **Add preset** on an empty slot.
- **Resolution page:** pick any resolution your display driver offers, with its aspect ratio. The refresh rate is kept when the new resolution supports it.
- **Refresh rate, Scale and Rotate chips:** change one setting at a time. Scale lists the steps Windows allows at the current resolution and shows the recommended one.
- **Keep changes? prompt:** after a manual resolution, refresh rate or rotation change, a themed 15-second countdown reverts the change unless you click **Keep changes**, so a mode your screen can't show never strands you.
- **Multiple monitors:** with more than one display, a **Display** row picks which one the flyout controls. Presets can name a monitor with `display=2`.
- **Auto-apply rules:** in the editor, set an app name (applied while it runs, restored when it exits) or a power source (AC or battery). A toggle in the flyout turns rules off.
- **Preset editor:** name, resolution, refresh rate, scale and rules, all in the flyout. **Use current display** copies what you have right now.
- **Tray icon:** shows the current scale as a number; hover to see resolution, refresh rate and scale.
- **Your own presets:** the editor writes `SwitchResW.ini`; you can still edit that text file (hidden options like `display` and `orientation` live there). Changes are picked up within a couple of seconds.
- **Start with Windows** toggle and an **About** page inside the flyout.
- **Command line:** `--apply`, `--scale`, `--res`, `--rotate`, `--info`, `--modes`, `--displays`, `--list-presets` for scripts.

## Presets

Presets live in `SwitchResW.ini`, next to the exe. It is created on first run with the three examples below. The flyout shows the first three; saving from the editor rewrites the file (comments are replaced by the standard header). It reloads automatically when it changes.

```ini
[3.2K]
width=3200
height=2000
scale=150%
frequency=165hz

[2K]
width=2560
height=1600
scale=125%
frequency=165hz

[1200p]
width=1920
height=1200
scale=100%
frequency=165hz
```

`[name]` (the label), `scale` and `frequency` are optional. Only use modes your display lists in Settings > Display > Advanced display. Run `SwitchResW.exe --modes` to print them.

More optional keys, per preset:

| Key | Example | Meaning |
|---|---|---|
| `scale` | `recommended` | Use whatever scale Windows recommends at that resolution (instead of a fixed %). |
| `display` | `2` | Apply to monitor 2 (`\\.\DISPLAY2`) instead of the one selected in the flyout. `--displays` lists the numbers. |
| `orientation` | `portrait` | `landscape`, `portrait`, `landscape-flipped`, `portrait-flipped` (or 0, 90, 180, 270). `width` and `height` are the resulting screen size. |
| `on_app` | `game.exe, other.exe` | Apply while any of these comma-separated processes is running, then restore the previous mode when the last one has exited (after a 5 second delay, so launchers handing over to a game do not flip the display). If several presets match, the first one in the file wins. In the editor, "Pick a running app" fills the list for you. |
| `on_power` | `battery` | Apply when the power source changes to `battery` or `ac`. An `on_app` rule in force wins. |

```ini
[Gaming]
width=2560
height=1600
scale=125%
frequency=165hz
on_app=eldenring.exe

[Saver]
width=1920
height=1200
scale=100%
frequency=60hz
on_power=battery
```

## Command line

```
SwitchResW.exe [--display N] --info | --modes | --displays | --list-presets | --apply N | --selftest
               | --scale PCT|rec | --res W H [HZ] | --rotate 0|90|180|270 | --version
SwitchResW.exe --show      start the tray app and open the flyout
```

`--selftest` is a read-only check of a multi-monitor setup: it lists every screen with its number and mode, and checks that each preset's target screen is connected and offers the preset's resolution and refresh rate (exit code 1 if anything is off).

For example `SwitchResW.exe --apply 2` applies the second preset, `SwitchResW.exe --scale 100` sets 100% scaling and `SwitchResW.exe --display 2 --res 1920 1080 60` changes the second monitor. Output goes to the parent console, so redirect it if you need to capture it.

## Build from source

No SDK needed. It uses the C# compiler that ships with Windows:

```powershell
git clone https://github.com/duckytheworrier/SwitchResW.git
cd SwitchResW
.\build.ps1
```

## Notes

- Multi-monitor and rotation are implemented from the Windows API docs, but only tested on a single, unrotated display so far. Reports are welcome.
- The flyout is per-monitor DPI aware and stays sharp even right after you change the scale. The Keep changes dialog follows the same rule.
- Scale changes use an undocumented Windows request (`DisplayConfigSetDeviceInfo`), the same one Windows Settings uses. A future Windows update could break it.
- Non-native resolutions look softer on LCD panels. If small text is the real problem, a higher scale at native resolution may be better.

## Similar tools

[ResoSwitch](https://github.com/dominikcebula/ResoSwitch), [MonitorSwitcher](https://github.com/fernandoenzo/MonitorSwitcher) and [ScaleSwitch](https://github.com/infinition/ScaleSwitch) are other open-source tray tools for display settings, with different feature sets.

## License

MIT, see [LICENSE](LICENSE).
