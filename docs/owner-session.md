# Owner session — first run on real hardware

Code is done and tested without hardware (143 tests). These steps need you at the PC, elevated (UAC).

## 0. Prepare
1. Install the PawnIO driver (https://pawnio.eu, official installer). LibreHardwareMonitor 0.9.6 needs it.
2. Build: `dotnet build -c Release` in the repo.
3. Leave **Dry run on** until step 4.

## 1. Spike — `tools/HwProbe` (elevated), write results to `docs/spike-results.md`
1. `HwProbe list` — note the CPU temp sensor name (expect "CPU Package"), GPU (expect "GPU Core"), every control id, which headers have a Control. Do any header names contain "CPU" or "PUMP"? (If not, every fan follows "hotter of CPU and GPU" — safe, but tell Claude.)
2. RPM pairing: for each header `HwProbe backend-set <id> 30`, check the matching fan RPM is the one that drops.
3. Restore: after a set press Enter, then `backend-restore`. Do Nuvoton headers go back to BIOS curve, RTX 3060 back to driver auto? Also close the window with X and with Ctrl+C mid-set — are fans restored?
4. GPU fans: can LHM set and release them? What minimum does the driver clamp to?

## 2. App in dry run
5. Run `src/PcMonitor.App/bin/Release/.../PcMonitor.exe`. Dashboard shows temps, fans, "Dry run" pill. HWiNFO duties must never change (also during Auto-configure). `%APPDATA%\PcMonitor\app.log` has only `[dry-run]` writes. guard.log has "Guard started".
6. Auto-configure in dry run: runs, Gemma answers, Apply is greyed out (by design).

## 3. Go live (Settings → Dry run off → restart app)
7. Delete any `%APPDATA%\PcMonitor\profile.json` from dry run. Run Auto-configure live; Apply. Check each fan restarts from a stop at its stall duty.
8. 60 °C rule: CPU stress → all fans 100% within ~1 s of 60 °C, back to curves below 57 °C. No "Control tick failed" spam in app.log.
9. Kill test: kill PcMonitor in Task Manager → within ~12 s guard.log "forcing fans to 100%", fans at 100%. Restart app → control resumes. Note: after a normal exit, do fans return to BIOS or stay at 100%? (LHM "default" side effect, ruling R9.)
10. Hang test: suspend the app process > 12 s (Resource Monitor) → guard fires; resume → loop takes over, guard relaunched in ~35 s.
11. Kill only PcMonitor.Guard → relaunched within ~35 s.
12. Normal Exit (tray) → guard.log "exited cleanly", fans on BIOS.
13. Exit during Auto-configure (CPU fan at a low test step) → fans end on BIOS.
14. Logoff/logon and sleep/resume with app running → no fan stuck at a manual duty; after resume fans still follow curves.
15. Autostart: Settings → turn on, log off/on → app in tray + guard running, no UAC prompt.

## Rulings Claude made for you (veto any)
- R1 .NET 10 instead of 8 (8 ended support Nov 2026). Cost if wrong: retarget.
- R2/R7 Hardware spike moved to this session (needs PawnIO + UAC).
- R3 build order change. No cost.
- R4 Trigger clamped 40–95 °C, release 1–10 °C below trigger.
- R5 folder name `Calibration/`.
- R6 load test aborts if CPU temp missing > 3 s.
- R8 GPU fans through LHM's own control, no separate NvAPI code — unless step 4 shows LHM can't drive the 3060.
- R9 Guard sets 100% and exits without "restoring" (LHM would restore the dead app's manual duty). Side effect checked in step 9.
- R10 Guard startup grace and stale marker handling.
- R11 Autostart code in Core.
- R12 UI style "Achromatic ledger", Segoe UI Variable font.
- R13 Fan control paused during Auto-configure (heartbeat kept alive).
- R14 App wiring list (guard relaunch, safe exit order, etc.).
- **R15 CPU *or* GPU ≥ 60 °C (or sensor lost) → every fan 100%.** Cost: GPU fans also spin up when only CPU is hot.
- R16 small review fixes folded in.
- DryRun still restores BIOS control on exit (safe direction).
- Heartbeat write failure is logged, does not force 100% every tick.

## Known minors left on purpose
Profile file write not atomic (bad file → safe defaults); stall measured on the way down (+5% margin — step 7 checks); second app instance exits silently; waking from sleep can trip the guard once (harmless); one bad curve on load discards the whole profile (logged, safe defaults); dashboard "not in profile" line may lag a tick.
