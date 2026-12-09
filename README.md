# SwitchResW

Switch your Windows display between resolutions, refresh rates and scale levels with one click from the system tray.

Pick a preset such as 3200x2000 at 150%, 2560x1600 at 125% or 1920x1200 at 100%, or change just the scale, without opening Windows Settings.

## Download

**[Download SwitchResW.exe](https://github.com/duckytheworrier/SwitchResW/releases/latest/download/SwitchResW.exe)** (23 KB, latest release)

All versions and checksums are on the [Releases page](https://github.com/duckytheworrier/SwitchResW/releases).

1. Download `SwitchResW.exe` and put it in a folder you'll keep, for example `C:\Tools\SwitchResW`.
2. Double-click it. A blue icon showing your current scale appears in the system tray (click `^` if it is hidden, and drag it out to keep it visible).
3. Click the icon and choose a preset.
4. Optional: tick **Start with Windows** in the menu.

Requires Windows 10 or 11. Nothing to install: it uses the .NET Framework that ships with Windows.

> **SmartScreen warning:** the exe is not code-signed, so Windows may show "Windows protected your PC" the first time. Click **More info**, then **Run anyway**. The full source is in this repo, and you can build it yourself (see below).

## Using it

- **Presets:** click a resolution to apply its resolution, refresh rate and scale together. The active one is ticked.
- **Scale:** the submenu changes only the scale. It lists the steps Windows allows at the current resolution and marks the recommended one.
- **Tray icon:** shows the current scale as a number; hover to see resolution, refresh rate and scale.
- **Edit presets...** opens the config file in Notepad.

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

## Build from source

No SDK needed. It uses the C# compiler that ships with Windows:

```powershell
git clone https://github.com/duckytheworrier/SwitchResW.git
cd SwitchResW
.\build.ps1
```

## Command line

```
SwitchResW.exe --info | --modes | --apply N | --scale PCT | --res W H [HZ] | --version
```

Output goes to the parent console, so redirect it if you need to capture it.

## Notes

- Primary display only.
- Scale changes use an undocumented Windows request (`DisplayConfigSetDeviceInfo`), the same one Windows Settings uses. A future Windows update could break it.
- Non-native resolutions look softer on LCD panels. If small text is the real problem, a higher scale at native resolution may be better.

## License

MIT, see [LICENSE](LICENSE).
