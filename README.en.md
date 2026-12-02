# DM Monitor

A minimal always-on-top desktop widget for Windows showing:

| Metric | Source |
|---|---|
| CPU usage | `GetSystemTimes` |
| **CPU temperature** | LibreHardwareMonitor + **PawnIO** driver (MSR) |
| **CPU fan speed** | Motherboard SuperIO (e.g. ITE IT8689E) |
| GPU usage / temperature / fan % | NVML (`nvml.dll`) |
| VRAM | NVML |
| RAM | `GlobalMemoryStatusEx` |
| SSD temperatures | LHM Storage (SMART over IOCTL) |

Features: frameless, topmost, draggable, collapsible (`▾` / `▸`), 1-second refresh,
values also appended to `%TEMP%\dm-monitor.log`.

## Requirements

- Windows 10 / 11 x64
- .NET Framework 4.7.2+
- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases) `net4x` DLLs in `libs/`
- [PawnIO](https://github.com/namazso/PawnIO.Setup/releases) driver:
  `PawnIO_setup.exe -install -silent`
- NVIDIA GPU (optional, only for the GPU row)

The app manifest requests **administrator** privileges: reading CPU MSR and SuperIO
requires kernel-level access.

## Build

```bat
build.bat
```

Or manually:

```bat
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
%CSC% /nologo /target:winexe /platform:anycpu /optimize+ ^
  /out:DM监控.exe /win32icon:app.ico /win32manifest:app.manifest ^
  /r:libs\LibreHardwareMonitorLib.dll /r:libs\HidSharp.dll ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll ^
  src\DmMonitor.cs
```

Ship `DM监控.exe` together with the `libs\*.dll` files.

## Usage

- Double-click the exe (UAC prompt → Yes).
- Drag by holding the left mouse button; it stops as soon as you release.
- Click `▾` to collapse to a title bar, `▸` to expand.
- `✕` closes it.
- Temperature colours: ≥80 °C orange, ≥90 °C red.

## Known limitations

- **CPU fan reports RPM only** — motherboard SuperIO usually exposes no PWM duty (`Control` is `null`).
- **CPU temperature requires PawnIO**; without it the value stays `—`.
- Only the first GPU and first CPU are used.
- Tested on Gigabyte Z790 EAGLE AX + i9-14900KF + RTX 5070 Ti.

See [../docs/pitfalls.md](../docs/pitfalls.md) for the full story of Windows driver restrictions.
