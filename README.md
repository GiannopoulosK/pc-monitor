# PC Monitor

A Windows fan controller and monitor, in the spirit of ASUS AI Suite. It reads your CPU and GPU temperatures, drives your motherboard fan headers, and can set up a fan curve for each fan on its own, with a local language model (Ollama or llama.cpp) or without one.

Built with C# and WPF on .NET 10, using [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) for sensors and fan control.

![Dashboard: temperatures, load, a five-minute chart and every fan with its own I / II / III mode](docs/screenshots/dashboard.png)

## Features

- **Safety rule:** every fan goes to 100% when the CPU or GPU reaches the trigger temperature (60 °C by default), whatever else is set. A separate guard process puts the fans back under BIOS control if the app crashes.
- **Auto-configure:** spins each fan through its speeds to find where it stalls and how fast it gets, then builds a curve per fan. It can ask a local model in Ollama (default `gemma4:12b`) or llama.cpp for curves fitted to your PC, or use a generic curve with no model at all.
- **Modes:** Silent, Standard and Full for all fans, plus I / II / III buttons to set one fan on its own. Silent ends at the trigger temperature; Full ends when both temperatures drop below 27 °C.
- **Quiet idle:** after a calm minute (CPU, GPU and RAM under 40%, temperatures under 45 °C), case fans stop and the CPU fan runs just above its stall speed.
- **Boost:** while a game or a local LLM is running, raises its priority, switches Windows to the High performance plan, and can apply a mild GPU overclock. Everything is put back when it stops.
- **Your fans, your names:** rename fans, choose which temperature each follows, drag to reorder, hide empty headers, and test any fan at 100% from Settings.
- Dark frosted-glass window with a mint glow, live temperature chart, and a tray icon.

## Screenshots

| Auto-configure | Settings |
| --- | --- |
| ![Auto-configure: a proposed curve for each fan, checked to reach 100% by 60 °C](docs/screenshots/autoconfig.png) | ![Settings: safety temperatures, dry run, quiet idle and boost options](docs/screenshots/settings.png) |

The screenshots use sample sensor data.

## Requirements

- Windows 10 or 11, run as administrator (needed to read sensors and set fan speeds).
- [.NET 10 SDK](https://dotnet.microsoft.com/download) to build.
- The [PawnIO](https://pawnio.eu) driver, which LibreHardwareMonitor 0.9.6 uses to reach the motherboard's fan controller.
- Optional, for language-model auto-configure: [Ollama](https://ollama.com) with a model pulled, or a running llama.cpp `llama-server` (put its address, usually `http://localhost:8080`, in Settings, **Server URL**).

## Build and run

```powershell
dotnet build -c Release
```

Then run `src\PcMonitor.App\bin\Release\net10.0-windows\PcMonitor.exe` as administrator.

- `--tray` starts it in the tray without opening the window.
- `--exit` tells a running copy to exit and hand the fans back to the BIOS.
- Settings > Start with Windows registers a logon task so it starts elevated without a prompt.

**Dry run is on at first:** the app reads sensors and logs the speeds it would set, without changing them. Turn it off in Settings when you have checked the readings, then restart the app.

Settings and fan profiles are stored in `%APPDATA%\PcMonitor`.

## Linux (untested on real hardware)

There is a Linux version with the same fan logic and the same look, rebuilt with [Avalonia](https://avaloniaui.net). So far it has only run against made-up sensors, never on a real Linux PC. Follow [docs/linux.md](docs/linux.md) to install it and check it step by step.

## Tests

```powershell
dotnet test
```

The tests use fake hardware, so they run without admin and without a fan controller.

## Project layout

| Folder | What it holds |
| --- | --- |
| `src/PcMonitor.Core` | Control loop, safety rule, curves, auto-configure, boost and LLM logic, with no hardware calls |
| `src/PcMonitor.Hardware` | LibreHardwareMonitor backend for sensors and fan control |
| `src/PcMonitor.App` | The WPF app and tray icon |
| `src/PcMonitor.Linux` | The Linux app: window, sensors, and the root helper that moves the fans |
| `src/PcMonitor.Guard` | Watchdog that restores BIOS fan control if the app dies |
| `tools/` | Hardware probe, a screenshot tool for the UI, and dev scripts |

## Caution

This software changes how your fans run. A wrong setting can let parts run hot. The safety rule and the guard are there to prevent that, but use it at your own risk, and keep an eye on temperatures the first time.

## License

[MIT](LICENSE)
