# Spike results — 2026-12-17 (HwProbe list + backend-read, elevated, PawnIO 2.2.0)

## Sensors
- CPU temp: `CPU Package` /intelcpu/0/temperature/8 (also Nuvoton `CPU Core`). Read 45–57 °C at 8–32 % load.
- GPU temp: `GPU Core` /gpu-nvidia/0/temperature/0, 30 °C idle.

## Fan controls (all 8 controllable)
| Id | Name | Duty at probe | RPM | Guess |
|----|------|---------------|-----|-------|
| /lpc/nct6796d/0/control/0 | Fan #1 | 34–37 % | ~560 | case/CPU fan |
| /lpc/nct6796d/0/control/1 | Fan #2 | 0–7 % | 290–410 | fan, still spins at 0 % |
| /lpc/nct6796d/0/control/2 | Fan #3 | 50 % | 0 | empty header |
| /lpc/nct6796d/0/control/3 | Fan #4 | 60 % | 0 | empty header |
| /lpc/nct6796d/0/control/4 | Fan #5 | 31–34 % | ~450 | case fan |
| /lpc/nct6796d/0/control/5 | Fan #6 | 100 % | ~1310 | probably AIO_PUMP header (front fan per owner) |
| /gpu-nvidia/0/control/1 | GPU Fan 1 | 100 % | ~2080 | RTX 3060 |
| /gpu-nvidia/0/control/2 | GPU Fan 2 | 100 % | ~2080 | RTX 3060 |

No header name contains "CPU" or "PUMP" → every fan follows "hotter of CPU and GPU" (safe default).

## Findings that need the owner
1. **ASUS AI Suite 3 and AsusFanControlService are running.** They drive the same Nuvoton headers, so PcMonitor going live would fight them. Must be closed/disabled before live tests.
2. **CPU Package already ~57 °C at light load.** The 60 °C rule will trip often (all fans 100 %).
3. **GPU fans at 100 % / 2080 RPM at 30 °C idle** — something else is forcing them (not PcMonitor; not running).

## Not done yet
RPM pairing (backend-set per header), restore behaviour, GPU min clamp — wait for finding 1.
