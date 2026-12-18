# Boost (phase 2) design

Owner's choices (2026-12-18): boost triggers are a local LLM (Ollama, or any local LLM run from a Claude or
Antigravity terminal) and games. GPU: mild overclock, undone automatically on a crash or at 75 °C GPU.
The fan rules do not change: 100% on every fan at 60 °C CPU or GPU always wins.

## What this hardware allows

- i7-8700 is non-K: multiplier locked. CPU boost = Windows "High performance" power plan (holds max turbo,
  no parking) + raised process priority. Nothing else.
- RAM speed is BIOS-only (XMP). Nothing at runtime.
- RTX 3060 via NVML (`C:\Windows\System32\nvml.dll`, public API, admin for writes):
  `nvmlDeviceSetGpcClkVfOffset` / `nvmlDeviceSetMemClkVfOffset` (MHz) and
  `nvmlDeviceSetPowerManagementLimit` (mW). Power limit: default 170 W, max 212 W, min 100 W.

## Parts

Core (`src/PcMonitor.Core/Boost/`), pure and unit tested:
- `WorkloadDetector`: from a process list (pid, parent pid, name, exe path), the set of pids using the
  GPU for compute, the Steam game folders, and whether Ollama has a model loaded, returns the boost target or
  none. Games win over LLMs.
  - Game: a process whose exe sits under `<steam library>\steamapps\common\<Folder>` → Game(Folder).
  - LLM: an inference process (ollama, ollama_llama_server, llama-server, llama-cli, koboldcpp, LM Studio,
    vllm) that is a GPU compute pid or Ollama has a model loaded; or any GPU compute pid whose parent chain
    holds claude / Antigravity (a local LLM started from those terminals) → Llm(name).
- `BoostController`: state machine. Enter after the target is seen 5 s in a row, leave 30 s after it is gone.
  GPU at or over `BoostGpuTempLimitC` (75): GPU offsets off for the rest of that boost (plan and priority
  stay), logged. No boost while auto-configure runs.
- `BoostPlan`: power plan high (bool), priority (AboveNormal | High), GPU power limit W, core offset MHz,
  memory offset MHz. Clamped to 0..`BoostMaxCoreMhz` (100), 0..`BoostMaxMemMhz` (500), power ≤ max.
  Defaults: LLM = high plan, AboveNormal, max power, +100 / +500. Game = same.
- Per-game plan from Gemma: asked only when no game runs (it needs VRAM), for Steam games without a cached
  plan, one at a time. Prompt gives the game name and this PC's hardware, asks for JSON
  `{coreOffsetMhz, memOffsetMhz, powerPct, priority, reason}`. Clamped, cached in
  `%APPDATA%\PcMonitor\boost-profiles.json`. Missing or bad reply = default plan.

Hardware (`src/PcMonitor.Hardware/`): `WindowsBoostBackend` implementing a Core `IBoostBackend`: active
power plan get/set (powercfg), process priority set, NVML init, read GPU temp / clocks / offsets / power limit,
write offsets and power limit, list GPU compute pids, Steam library folders (registry SteamPath +
`steamapps\libraryfolders.vdf`). Dry run: logs, writes nothing.

Restore, every path: on boost exit, on app exit, and at app start when `boost-active.json` (the originals,
written before the first change) is still there. The Guard, when it trips on a dead app, also puts the GPU back
(offsets 0, default power limit) and the saved power plan.

App: settings `Boost` (on), `BoostGpuOverclock` (on), limits above. Dashboard finding line gains the boost
state, e.g. "Boost · Cyberpunk 2077 · GPU +100/+500 MHz, 212 W". Settings gets a "Boost" section with the
two toggles.

HwProbe: `boost-status` (what the detector sees now, GPU readings) and `boost-test` (applies the LLM plan
for 20 s, prints clocks, offsets, power, restores, prints again).
