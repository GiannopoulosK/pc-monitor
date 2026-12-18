# Morning report: 2026-12-18

Branch `fan-autoconfig`, not merged, not pushed. Tests: Core 151, Hardware 12, App 28, all pass.

## Phase 1: fans (live on this PC)

| Check | Result |
|---|---|
| In-app Auto-configure → Apply | Done 04:19. All 8 fan tests, CPU load test, Gemma curves. `profile.json` saved, fans follow it. |
| 60 °C rule | Every curve reaches 100% by 60 °C. The validator enforces it. |
| Heat spike during auto-configure | Fans stay at 100% until 55 °C, then that fan is retested (3 tries at most). |
| App crash (force kill) | Guard set all 8 fans to 100% and undid the boost. |
| App frozen 20 s | Guard forced 100% after 10 s, and the app recovered. |
| Guard killed | App starts a new one (60 s minimum gap). |
| Clean exit (`PcMonitor.exe --exit`, same code as tray Exit) | Fans handed back, boost undone, guard stops without forcing 100%. |
| Autostart | Task `PcMonitor`, at logon, highest rights, no time limit. |

The tray menu itself was not clicked (Windows 11 hides tray icons from automation). `--exit` runs the same code.

## Phase 2: boost (prototype)

- LLM: Ollama, llama-server, or a GPU process started from Claude or Antigravity. Boosts only while the GPU is over 30% busy. Ollama keeps gemma4 loaded forever, so "model loaded" alone is not enough.
- Game: any process under `steamapps\common\<Game>`. Games win over LLMs. Tested live at 04:25 with Splendor, started through Steam: High-performance plan, 212 W and the driver reading +100 MHz core / +400 MHz memory (Gemma's plan for it) while it ran; Balanced, 170 W and 0/0 within 45 s after it closed. Also tested with a fake game. Gemma then wrote a per-game plan to `boost-profiles.json`.
- Boost = High-performance plan, process priority, GPU +100 MHz core / +500 MHz memory, 212 W. GPU offsets go off at 75 °C. Everything is restored on exit, crash, freeze or app start. Checked on the real RTX 3060.

## Not done or not checked

- Fan names are still "Fan #1…" (Settings → names). Headers 3 and 4 have no fan, so they read 0 rpm at 100%.
- If the guard undoes a boost, the app still shows it as boosted until that workload ends.
- GPU load: a 3-minute sample at 04:29-04:32 found only two processes on the GPU: `wallpaper-machine.exe` (6-23%) and `ffmpeg.exe` (5%). The GPU stayed at 41-43 °C, with no spike during the sample. So the earlier spikes to 60 °C came from one of these two, most likely wallpaper-machine, since it is the one whose load jumps around. Auto-configure waits out such spikes with the fans at 100%.

## Admin runner

`PcMonitorDev` is now **disabled**, because it ran any script in `tools\devrun` as admin. In an admin PowerShell:

- Turn it back on: `Enable-ScheduledTask PcMonitorDev`
- Delete it: `Unregister-ScheduledTask PcMonitorDev -Confirm:$false`
