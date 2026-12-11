# SwitchResW: Windows resolution switcher with DPI scaling

A tiny Windows system tray app to **switch screen resolution, refresh rate and DPI scaling with one click**, without opening Windows Settings.

Most resolution switchers change only the resolution and refresh rate. In SwitchResW one preset sets **resolution, refresh rate and scale together**, so going from 3200x2000 at 150% to 1920x1200 at 100% is a single click.

![SwitchResW tray menu showing resolution presets and a Scale submenu](docs/menu.png)

## Why

- You want to **change resolution without opening Settings**, for example drop to a lower resolution for a screen share, a game or a recording, then go back.
- You want to **switch scaling from 150% to 100%** (or any other step) at the same time as the resolution, so text stays readable.
- You want a small, free, open-source tool in the tray: a 32 KB exe, about 27 MB of RAM, no installer and no dependencies.

Works on Windows 10 and 11 and changes the primary display.

## Download

**[Download the latest release](https://github.com/duckytheworrier/SwitchResW/releases/latest)**: get `SwitchResW-vX.Y.exe` (about 32 KB) from the Assets list.

All versions and checksums are on the [Releases page](https://github.com/duckytheworrier/SwitchResW/releases).

1. Download `SwitchResW-vX.Y.exe` and put it in a folder you'll keep, for example `C:\Tools\SwitchResW`. You can rename it.
2. Double-click it. A blue icon showing your current scale appears in the system tray (click `^` if it is hidden, and drag it out to keep it visible).
3. Click the icon and choose a preset.
4. Optional: tick **Start with Windows** in the menu.

Nothing to install: it uses the .NET Framework that ships with Windows.

> **SmartScreen warning:** the exe is not code-signed, so Windows may show "Windows protected your PC" the first time. Click **More info**, then **Run anyway**. The full source is in this repo, and you can build it yourself (see below).

## Features

- **Resolution, refresh rate and scale presets:** click one to apply all three. The active preset is ticked.
- **Scale submenu:** change only the DPI scale (100%, 125%, 150%, 175%, 200% and more). It lists the steps Windows allows at the current resolution and marks the recommended one.
- **Resolution submenu:** pick any resolution your display driver offers, without a preset. The refresh rate is kept when the new resolution supports it.
- **Refresh rate submenu:** change only the refresh rate. It lists the rates your display offers at the current resolution.
- **About:** shows the version, author and a link to this repo.
- **Tray icon:** shows the current scale as a number; hover to see resolution, refresh rate and scale.
- **Your own presets:** edit a plain text file, no rebuild needed.
- **Start with Windows** toggle and an **Edit presets...** shortcut in the menu.
- **Command line:** `--apply`, `--scale`, `--res`, `--info`, `--modes` for scripts and hotkey tools.

## Presets

Presets live in `SwitchResW.ini`, next to the exe. It is created on first run with the three examples below, and reloads every time you open the menu.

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

`[name]` (the menu label), `scale` and `frequency` are optional. Only use modes your display lists in Settings > Display > Advanced display. Run `SwitchResW.exe --modes` to print them.

## Command line

```
SwitchResW.exe --info | --modes | --apply N | --scale PCT | --res W H [HZ] | --version
```

For example `SwitchResW.exe --apply 2` applies the second preset and `SwitchResW.exe --scale 100` sets 100% scaling. Output goes to the parent console, so redirect it if you need to capture it.

## Build from source

No SDK needed. It uses the C# compiler that ships with Windows:

```powershell
git clone https://github.com/duckytheworrier/SwitchResW.git
cd SwitchResW
.\build.ps1
```

## Notes

- Primary display only.
- Scale changes use an undocumented Windows request (`DisplayConfigSetDeviceInfo`), the same one Windows Settings uses. A future Windows update could break it.
- Non-native resolutions look softer on LCD panels. If small text is the real problem, a higher scale at native resolution may be better.

## Similar tools

[ResoSwitch](https://github.com/dominikcebula/ResoSwitch), [MonitorSwitcher](https://github.com/fernandoenzo/MonitorSwitcher) and [ScaleSwitch](https://github.com/infinition/ScaleSwitch) are other open-source tray tools for display settings, with different feature sets.

## License

MIT, see [LICENSE](LICENSE).
