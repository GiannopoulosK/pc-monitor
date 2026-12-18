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
- Game: any process under `steamapps\common\<Game>`. Games win over LLMs. Tested with a fake game. Gemma then wrote a per-game plan to `boost-profiles.json`.
- Boost = High-performance plan, process priority, GPU +100 MHz core / +500 MHz memory, 212 W. GPU offsets go off at 75 °C. Everything is restored on exit, crash, freeze or app start. Checked on the real RTX 3060.

## Not done or not checked

- Fan names are still "Fan #1…" (Settings → names). Headers 3 and 4 have no fan, so they read 0 rpm at 100%.
- No real game tested, only the fake one. A launch of Moon Sweepers through Steam stopped at Steam's launch-option dialog, which needs you, so I closed Steam again. Game detection only needs the game's process under `steamapps\common`, the same rule the fake game passed.
- If the guard undoes a boost, the app still shows it as boosted until that workload ends.
- GPU load: `C:\dev\wallpaper machine\...\wallpaper-machine.exe` is the steady user (about 13% at 04:21, per-process GPU counters). Together with the ffmpeg job it is the likely cause of the 100% bursts that hit 60 °C.

## Admin runner

`PcMonitorDev` is now **disabled**, because it ran any script in `tools\devrun` as admin. In an admin PowerShell:

- Turn it back on: `Enable-ScheduledTask PcMonitorDev`
- Delete it: `Unregister-ScheduledTask PcMonitorDev -Confirm:$false`
