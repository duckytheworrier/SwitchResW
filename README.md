# SwitchResW

A tiny Windows tray app that switches the primary display's **resolution**, **refresh rate** and **DPI scale** with one click.

- 23 KB exe, about 27 MB RAM, no install and no dependencies (.NET Framework 4.x is built into Windows 10/11)
- Right-click or left-click the tray icon to pick a preset
- The icon shows the current scale; hover for mode and scale
- **Scale** submenu changes only the scale, listing the steps Windows allows at the current resolution
- Optional start with Windows

## Presets

Edit `SwitchResW.ini` (next to the exe, created on first run). Presets reload every time the menu opens.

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

`[name]`, `scale` and `frequency` are optional. Use only modes your panel lists (Settings > Display > Advanced display); `SwitchResW.exe --modes` prints them.

## Build

No SDK needed, it uses the C# compiler that ships with Windows:

```powershell
.\build.ps1
```

## Command line

```
SwitchResW.exe --info | --modes | --apply N | --scale PCT | --res W H [HZ]
```

Output goes to the parent console, so redirect it if you need to capture it.

## Notes

- Primary display only.
- Setting the scale uses the undocumented `DisplayConfigSetDeviceInfo` request, the same one Windows Settings uses. A future Windows update could break it.
- Non-native resolutions look softer on LCDs. If small text is the real problem, a higher scale at native resolution may be better.

## License

MIT, see [LICENSE](LICENSE).
