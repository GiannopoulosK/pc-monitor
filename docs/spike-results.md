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
3. GPU fans at 100 % at idle — **solved**: AI Suite was forcing them. After closing it the 3060 idles at 0 RPM (driver fan-stop).

## RPM pairing + restore (AI Suite closed, each control set to 30 % for ~7 s)
- control/0 ↔ fan/0: 541 → 469 RPM. ✔
- control/1 ↔ fan/1: 325 → 1147 RPM (BIOS had it at ~0 %). ✔
- control/2, control/3: no RPM either way → empty headers. ✔
- control/4 ↔ fan/4: 430 → 391 RPM (duty only moved 33→30 %, small but consistent). ✔
- control/5 ↔ fan/5: 1322 → 558 RPM. ✔ (the AIO_PUMP header with the front fan)
- Nuvoton restore: after each run duties went back to their BIOS values. ✔
- **GPU:** asking 30 % read back as **77 %** (driver clamp/mapping), and the spinning fan showed on the *other* index (set control/1 → fan/2 spun; set control/2 → fan/1 spun). Could be spin-up lag; both GPU fans move together so impact is low.
- **GPU restore:** right after restore fans sat at 77 % / ~1300 RPM; a minute later 50 % / ~1210 RPM at 40 °C — looks like driver auto ramping down, not a stuck duty. Recheck once idle.

## Not done
Ctrl+C / window-close restore (needs a visible console), live app tests (owner checklist steps 7–15).

## First app run (dry run)
- Crash at start: H.NotifyIcon rejected the code-drawn tray bitmap → fixed in 6089ea5 (real Icon).
- The crash made the guard force all fans to 100 % even in dry run → fixed in 6089ea5 (no guard in dry run).
- **R9 confirmed:** after a guard trip, `backend-restore` from a new process can NOT return Nuvoton headers to BIOS auto (LHM restores the 100 % it found). Only a reboot (or AI Suite) brings back BIOS curves. GPU fans did return to driver auto.
- Second run: app stays up, guard not started, only `[dry-run]` lines. Minor: dry run logs 8 lines per second (app.log grows ~2 MB/h; rotates at 5 MB).

## Live run (dry run off, default curves, no Auto-configure yet)
- Start: guard launched; all 8 fans driven by the app (55 % at CPU/GPU 41 °C). The stuck 100 % from the dry-run crash cleared. ✔
- **Kill test (step 9):** killed PcMonitor at 18:55:09 → guard "forcing fans to 100 %" at 18:55:13, all 8 fans set by 18:55:14 (~5 s). ✔
- Restart after kill: new guard, control resumed (52 % at 45 °C). ✔
- CPU load (12 busy threads, 45 s): fans ramped to 96 % on the curve; CPU Package peaked ~54 °C, so the 60 °C trigger itself did not fire. 30 s after load: back to 58 %. ✔
- One "Heartbeat write failed: file in use" (guard reading at the same moment). Logged, harmless once; watch for repeats.

## Still open (need the owner at the screen)
Auto-configure + Apply (step 7), 60 °C trigger with a heavier load, hang test, guard-only kill, tray Exit, logoff/sleep, autostart.
