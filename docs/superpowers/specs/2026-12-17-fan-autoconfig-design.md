# PC Monitor — Fan Auto-Configure (v1) Design

Date: 2026-12-17
Status: draft, awaiting owner approval

## Intent

A Windows tray app for the owner's own PC, in the spirit of ASUS AI Suite / Fan Xpert.
It shows live temps, clocks and fan speeds. One **Auto-configure** button tests the PC,
sends the results to a local LLM (Gemma via Ollama), and gets back fan curves tuned to
*this* PC. The owner reviews them and applies. No hand-drawing curves.

Why: the owner wants AI Suite-style fan tuning, but driven by their own PC's measured
data instead of fixed presets, and run by a local model.

## Target machine (measured 2026-12-17)

- Board: ASUS TUF H370-PRO GAMING (Nuvoton Super I/O fan chip, exact model found at runtime)
- CPU: Intel i7-8700 (locked, non-K)
- GPU: NVIDIA RTX 3060, driver 621.01, power limit 170 W (max 212 W)
- Ollama on `localhost:11434` with `gemma4:12b` (also `qwen4:35b-a3b`, `qwen3.5:0.8b`)
- One front case fan is plugged into the **AIO_PUMP** header
- .NET runtime present, **.NET SDK not installed** (must install .NET 8+ SDK)

## Goals (v1)

1. Live dashboard: CPU/GPU temps, loads, clocks; every fan's RPM and duty %.
2. Auto-configure button that runs:
   1. **Fan test**: each motherboard fan header ramped 0→100% in steps, RPM logged; finds
      stall/start duty and max RPM. A header whose RPM does not follow the duty is marked
      **fixed speed** and the UI tells the owner to switch it to PWM/DC in BIOS
      (expected possible case: AIO_PUMP).
   2. **Load test, ~2 min**: CPU + GPU stressed together; temp rise and plateau recorded.
   3. **Ask Gemma**: hardware list + fan test + load test → JSON fan curves, one per fan
      (case fans and the RTX 3060's own fans), plus a short reason per curve.
   4. **Validate + clamp**, then show a preview (curves + reasons). Owner clicks Apply.
3. Background control loop applies the active curves (~1 s tick) while the app runs.
4. Save/load the applied profile; it is re-applied on app start.

## Hard safety rules (code, never the LLM)

- CPU temp ≥ **60 °C** → every fan the CPU drives goes 100%.
- GPU temp ≥ **60 °C** → the RTX 3060's fans **and** the case fans go 100%.
- No curve point below a fan's measured stall duty (except an explicit 0% stop the
  fan test proved safe — v1: never stop a fan).
- Curves must be monotonic (non-decreasing); fixed up if not.
- Invalid / unparsable / timed-out LLM reply → no change, error shown, old profile stays.
- On app exit or crash → hand fan control back to BIOS/driver defaults.
- Sensor read failure for > a few seconds → all controlled fans 100%.
- The AIO_PUMP header is labelled to the LLM as a **case fan**, not a pump.

Note to owner: an i7-8700 under gaming load often passes 60 °C on air, so fans will
often be at full while gaming. The 60 °C value lives in settings and can be raised.

## Non-goals (v1)

- CPU / GPU / RAM clock or power changes (deferred to project 2, "boost").
- Game / LLM / agent detection, per-game profiles (project 2).
- Other PCs or boards; installer; auto-update; multi-language.
- Writing curves into BIOS.

## Anti-goals

- A curve the LLM produced being applied without passing the safety rules.
- Fans left at low speed after the app dies.
- A pretty dashboard that hides which fan is which.

## Approaches considered

| Option | Trade-off |
|---|---|
| **All C# (.NET) — chosen** | One program; LibreHardwareMonitor and NVIDIA wrappers are .NET-native; least code. Needs .NET and admin. |
| Rust + C# helper | Rust UI/logic, C# only for fan chip. Two programs + IPC for little gain. |
| Pure Rust | Own Super I/O register code; riskiest, chip-specific. |
| Companion to FanControl | Least code, but two apps and can't grow into "boost". Dropped. |

Owner picked **all C#**.

## Decided how

- Language: C# on .NET 8+.
- Sensors + motherboard fans: **LibreHardwareMonitorLib** (NuGet). Runs as admin.
- LLM: **Ollama HTTP API**, model `gemma4:12b`, JSON-schema constrained output
  (`format` field). Model name is a setting so a smaller one can be tried later.
- Build: done by Sonnet/Haiku subagents, Opus orchestrates and takes the hardest tasks.

## Builder's calls (proposed, owner may override)

- **UI: WPF** (native Windows, tray via `H.NotifyIcon`, charts via ScottPlot or
  LiveCharts2). Visual style dealt from the design-taste skill's app-screen run.
- **RTX 3060 fan control: NVAPI** (via NvAPIWrapper or direct P/Invoke). First task is a
  spike proving the app can set and release GeForce fan speed on this driver. If it
  cannot, GPU fans stay on the driver's own curve and only case fans react to GPU temp.
- **Load test**: built-in CPU burn (all threads, busy math) + GPU load via a small
  compute/D3D workload; or skip GPU stress if too complex and measure under the owner's
  normal game instead. Spike decides.
- Fan-chip writes guarded by a "dry run" mode for first runs (log what it would set).
- Profiles stored as JSON in `%APPDATA%\PcMonitor\`.
- Tests: unit tests for curve validation/clamping, safety rules, LLM-reply parsing
  (with recorded bad replies). Hardware parts tested by hand on this PC.

## Calls settled after builder check (orchestrator's calls)

- **60 °C rule = curve end + override.** Every curve must reach 100% at or before 60 °C
  (validator enforces). Gemma only shapes the region below 60 °C. Separate override in
  the control loop on raw 1 s readings; releases at 57 °C (hysteresis). Curves themselves
  use a few-second moving average to avoid fan hunting.
- **Which temp drives which fan.** Each fan gets a source: CPU_FAN → CPU temp; every
  other header (CHA_FANx, AIO_PUMP) and GPU fans → max(CPU curve, GPU curve) by default.
  Shown in the UI and editable per fan. Gemma gets the mapping as input, it does not pick it.
- **Not controllable.** If the fan test shows no header accepts writes (Q-Fan / EC owns
  them), app falls to monitor-only and tells the owner what to change in BIOS.
  Spike #1 checks this before anything else.
- **Load test.** Fans held at 100% during the test (the 60 °C rule would force it anyway);
  the result describes cooling capacity. Abort at CPU 90 °C or GPU 83 °C.
  GPU stress is in only if the spike finds a simple way; otherwise CPU-only test plus
  live GPU data from normal use.
- **GPU fan fallback.** If NVAPI can't set GeForce fans on driver 621.01, GPU fans stay
  on the driver's curve; case fans still react to GPU temp. No third-party tools.

## Owner decision: autostart + guard

- App starts at Windows login, elevated, via a Task Scheduler task ("run with highest
  privileges"), so no UAC prompt each boot.
- A tiny separate **guard** process watches the app (heartbeat / process handle). If the
  app dies or hangs, the guard sets every controlled fan back to BIOS/driver control
  (or 100% if handing back fails), then exits. Guard restarts with the app.
- Between boot and app start, fans run on BIOS curves (normal behaviour).

## Open for builder

- Exact curve shape (point count, hysteresis/smoothing values).
- Fan test step size and settle time per step.
- Prompt wording for Gemma.
