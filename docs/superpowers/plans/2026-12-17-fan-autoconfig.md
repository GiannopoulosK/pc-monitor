# Fan Auto-Configure (v1) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Windows tray app that monitors the PC, and on one button press tests the fans, asks local Gemma for fan curves, validates them against hard safety rules, and runs them — with a guard process that hands fans back to BIOS if the app dies.

**Architecture:** Pure logic (curves, safety, LLM reply parsing, profiles, fan/load test procedures, control loop) lives in `PcMonitor.Core` behind an `IHardwareBackend` interface and is unit-tested with a fake backend. `PcMonitor.Hardware` implements the interface with LibreHardwareMonitorLib + NVAPI. `PcMonitor.App` (WPF) is the UI, tray and control loop host. `PcMonitor.Guard` is a tiny console watchdog.

**Tech Stack:** .NET 8 (LTS) SDK, C#, xUnit, LibreHardwareMonitorLib (NuGet), NvAPIWrapper.Net (NuGet) or P/Invoke to nvapi64.dll, WPF, H.NotifyIcon.Wpf, ScottPlot.WPF, System.Text.Json, Ollama HTTP API.

**Spec:** `docs/superpowers/specs/2026-12-17-fan-autoconfig-design.md` — read it before your task.

## Global Constraints

- Target `net8.0-windows` for App/Hardware/Guard, `net8.0` for Core and its tests.
- Hardware access needs admin: App and Guard ship `app.manifest` with `requireAdministrator`.
- Safety threshold default **60 °C** for CPU and GPU, release at **57 °C**; both configurable in settings.
- Every validated curve reaches **100% at or before 60 °C** (the configured threshold).
- No curve point below the fan's measured stall duty; v1 never stops a fan (min duty > 0).
- Sensor (CPU or GPU temp) missing/NaN for **> 3 s** → all controlled fans 100%.
- Load test aborts at **CPU 90 °C** or **GPU 83 °C**; fans held at 100% during it.
- Ollama base URL `http://localhost:11434`, default model `gemma4:12b`, model is a setting.
- LLM request timeout **120 s**; on timeout/parse failure keep the old profile.
- AIO_PUMP header is described to the LLM as a **case fan**.
- Data folder `%APPDATA%\PcMonitor\` (`profile.json`, `settings.json`, `heartbeat`, logs).
- Dry-run setting: when on, backend logs intended duties and writes nothing. Default **on** until owner turns it off.
- Commit after each task; messages end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. Gemma returns curves for unknown fan ids, or omits a fan → unknown ids ignored, missing fans get `FanCurve.SafeDefault(stallDuty)`. Test in Task 4.
2. Ollama not running / model not pulled / HTTP 404 → `AutoConfigResult` with `Ok=false` and a readable `Error`, profile unchanged. Test in Task 4.
3. Gemma uses 0–1 duty scale or °F temps → reply rejected (duty must be 0–100 and some point > 1; temps 20–100). Test in Task 4.
4. Fan ids in saved profile don't match the hardware after reboot/library update → unmatched hardware fans get safe default curve, warning shown. Test in Task 5.
5. Temperature sensor returns NaN or null intermittently → treated as missing; only > 3 s continuous loss forces 100%. Test in Task 3.

## File Structure

```
PcMonitor.sln
src/PcMonitor.Core/            pure logic, no hardware deps
  Hardware/IHardwareBackend.cs  interface + FanChannel, SensorSnapshot records
  Curves/FanCurve.cs            CurvePoint, FanCurve, Evaluate, SafeDefault
  Curves/CurveValidator.cs      fix/validate rules
  Control/SafetyOverride.cs     60/57 hysteresis, sensor loss
  Control/DutyPlanner.cs        source mapping + smoothing → duties
  Control/ControlLoop.cs        1 s tick, heartbeat
  Llm/OllamaClient.cs           HTTP call with JSON schema
  Llm/PromptBuilder.cs          builds request from test results
  Llm/ReplyParser.cs            JSON → curves, rejects nonsense
  Profiles/Profile.cs + ProfileStore.cs + Settings.cs
  Tests/FanTest.cs + LoadTest.cs + AutoConfigurator.cs
src/PcMonitor.Hardware/         LhmBackend.cs, NvGpuFans.cs, DryRunBackend.cs
src/PcMonitor.App/              WPF app, tray, views, autostart
src/PcMonitor.Guard/            watchdog console
tools/HwProbe/                  spike console (Task 1), kept for diagnostics
tests/PcMonitor.Core.Tests/     xUnit, FakeBackend.cs
```

## Agent assignment (orchestrator's call)

Task 1 → Opus (orchestrator) with owner present. Tasks 2, 3 → Haiku. Tasks 4–10 → Sonnet. Task 11 → Sonnet with design-taste-frontend (`--app`). Escalate to Opus if a Sonnet task fails review twice.

---

### Task 1: Toolchain + hardware spike (Opus, owner present)

**Files:**
- Create: `PcMonitor.sln`, `tools/HwProbe/HwProbe.csproj`, `tools/HwProbe/Program.cs`, `.gitignore` (dotnet template), `docs/spike-results.md`

**Interfaces:** Produces: facts written to `docs/spike-results.md` that Tasks 6 and 11 read — fan-chip name, list of control ids + sensor ids, which headers accept writes, whether NVAPI can set/release RTX 3060 fan speed, whether `RestoreDefault` (LHM `Control.SetDefault()`) actually returns fans to BIOS curve.

- [ ] **Step 1:** Install SDK: `winget install Microsoft.DotNet.SDK.8 --silent`; verify `dotnet --list-sdks` shows `8.0.x`.
- [ ] **Step 2:** `dotnet new sln`, `dotnet new console -o tools/HwProbe`, add LibreHardwareMonitorLib + NvAPIWrapper.Net, admin manifest.
- [ ] **Step 3:** HwProbe `list`: print every hardware, sensor (type, id, value) and every `Control` sensor id.
- [ ] **Step 4:** HwProbe `set <controlId> <pct>` / `reset <controlId>`: set software value, print RPM every 1 s for 10 s, then `SetDefault()`. Owner watches/listens.
- [ ] **Step 5:** HwProbe `gpufan <pct>` / `gpufan reset` via NVAPI cooler API.
- [ ] **Step 6:** Run each command elevated on this PC; record results in `docs/spike-results.md` (per header: responds yes/no, min RPM %, AIO_PUMP behaviour; GPU fan: works yes/no).
- [ ] **Step 7:** If no motherboard header accepts writes → stop and report to owner (spec: monitor-only fallback; BIOS change advice). Commit.

### Task 2: Solution skeleton + curve model (Haiku)

**Files:**
- Create: `src/PcMonitor.Core/PcMonitor.Core.csproj`, `src/PcMonitor.Core/Hardware/IHardwareBackend.cs`, `src/PcMonitor.Core/Curves/FanCurve.cs`, `tests/PcMonitor.Core.Tests/PcMonitor.Core.Tests.csproj`, `tests/PcMonitor.Core.Tests/FakeBackend.cs`, `tests/PcMonitor.Core.Tests/FanCurveTests.cs`

**Interfaces:** Produces:
```csharp
public enum FanKind { Motherboard, Gpu }
public record FanChannel(string Id, string Name, FanKind Kind, bool Controllable);
public record SensorSnapshot(DateTime At, double? CpuTempC, double? GpuTempC, double? CpuLoadPct,
    double? GpuLoadPct, double? CpuClockMhz, double? GpuClockMhz,
    IReadOnlyDictionary<string,double?> FanRpm, IReadOnlyDictionary<string,double?> FanDutyPct);
public interface IHardwareBackend : IDisposable {
    IReadOnlyList<FanChannel> Fans { get; }
    SensorSnapshot Read();
    void SetDuty(string fanId, double pct);   // 0..100
    void RestoreDefault(string fanId);        // back to BIOS/driver control
}
public record CurvePoint(double TempC, double DutyPct);
public sealed class FanCurve { public FanCurve(IReadOnlyList<CurvePoint> points); IReadOnlyList<CurvePoint> Points;
    double Evaluate(double tempC); static FanCurve SafeDefault(double stallDutyPct, double fullAtC = 60); }
```
`FakeBackend`: settable snapshot, records every `SetDuty`/`RestoreDefault` call.

- [ ] **Step 1:** Tests: `Evaluate` interpolates linearly (points (30,20),(60,100): 45 °C → 60); clamps below first/above last point; `SafeDefault(25)` gives 25% at 30 °C and 100% at 60 °C.
- [ ] **Step 2:** Run `dotnet test tests/PcMonitor.Core.Tests` → FAIL (types missing).
- [ ] **Step 3:** Implement. Points sorted by temp in ctor.
- [ ] **Step 4:** Run tests → PASS. Commit.

### Task 3: Safety override (Haiku)

**Files:** Create `src/PcMonitor.Core/Control/SafetyOverride.cs`, `tests/PcMonitor.Core.Tests/SafetyOverrideTests.cs`

**Interfaces:** Produces:
```csharp
public record SafetyState(bool CpuHot, bool GpuHot, bool SensorLost);
public sealed class SafetyOverride { SafetyOverride(double triggerC = 60, double releaseC = 57, TimeSpan? lossTimeout = null /*3 s*/);
    SafetyState Update(double? cpuC, double? gpuC, DateTime now); }
```
- [ ] **Step 1:** Tests: CPU 59.9 → not hot; 60.0 → hot; then 58 → still hot; 56.9 → released. Same for GPU. NaN/null CPU for 2 s → `SensorLost` false; for 3.1 s continuous → true; a valid reading resets the timer.
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement (NaN treated as null). **Step 4:** Run → PASS. Commit.

### Task 4: LLM — prompt, Ollama client, reply parser (Sonnet)

**Files:** Create `src/PcMonitor.Core/Llm/PromptBuilder.cs`, `OllamaClient.cs`, `ReplyParser.cs`; tests `tests/PcMonitor.Core.Tests/Llm/*Tests.cs` + `tests/.../Llm/replies/*.json` (recorded good and bad replies).

**Interfaces:** Consumes `FanCurve`, `FanChannel`. Defines here (Task 7 uses them): `FanTestResult(string FanId, double StallDutyPct, double MaxRpm, bool FixedSpeed, IReadOnlyList<(double Duty,double Rpm)> Steps)`, `LoadTestResult(TimeSpan Duration, bool Aborted, string? AbortReason, IReadOnlyList<SensorSnapshot> Samples)`.
Produces:
```csharp
public record FanCurveSuggestion(string FanId, FanCurve Curve, string Reason);
public record AutoConfigReply(IReadOnlyList<FanCurveSuggestion> Curves);
string PromptBuilder.Build(IReadOnlyList<FanChannel> fans, IReadOnlyList<FanTestResult> fanTests,
    LoadTestResult load, IReadOnlyDictionary<string,FanSource> sources, double fullAtC);
Task<string> OllamaClient.GenerateAsync(string prompt, JsonElement schema, CancellationToken ct); // POST /api/generate, stream:false, format:schema; model+baseUrl from ctor; 120 s timeout
ParseOutcome ReplyParser.Parse(string json, IReadOnlyList<FanChannel> fans); // ParseOutcome(AutoConfigReply? Reply, IReadOnlyList<string> Errors)
static JsonElement ReplyParser.Schema { get; }
```
- [ ] **Step 1:** Tests: prompt lists every fan by id + name, labels the AIO_PUMP fan "case fan (on AIO_PUMP header)", includes stall duty, plateau temps, and the 60 °C rule. Parser: good reply → curves; unknown fan id ignored with error note; duty > 100 or all duties ≤ 1 → rejected; temp outside 20–100 → rejected; malformed JSON → `Reply == null`. Client against fake `HttpMessageHandler`: 404 / connection refused / timeout → exception with readable message naming the model and URL.
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS.
- [ ] **Step 5:** Manual: one real call to local `gemma4:12b` with a canned prompt, save the reply into `replies/real-gemma.json`, add a test that it parses. Commit.

### Task 5: Validator, duty planner, profiles, settings (Sonnet)

**Files:** Create `Curves/CurveValidator.cs`, `Control/DutyPlanner.cs`, `Profiles/Profile.cs`, `Profiles/ProfileStore.cs`, `Profiles/Settings.cs` + tests.

**Interfaces:** Produces:
```csharp
public enum FanSource { Cpu, Gpu, MaxCpuGpu }
public record FanLimits(double StallDutyPct, double FullAtC);
public record ValidationResult(FanCurve Curve, IReadOnlyList<string> Fixes);
ValidationResult CurveValidator.Fix(FanCurve c, FanLimits l);
public record FanProfileEntry(string FanId, FanCurve Curve, FanSource Source, double StallDutyPct, string Reason);
public record Profile(DateTime CreatedAt, string Model, IReadOnlyList<FanProfileEntry> Fans);
public record Settings(double TriggerC = 60, double ReleaseC = 57, string OllamaUrl = "http://localhost:11434",
    string Model = "gemma4:12b", bool DryRun = true, IReadOnlyDictionary<string,FanSource>? SourceOverrides = null);
ProfileStore(string folder); Profile? Load(); void Save(Profile p); Settings LoadSettings(); void SaveSettings(Settings s);
IReadOnlyDictionary<string,double> DutyPlanner.Compute(Profile p, IReadOnlyList<FanChannel> fans,
    double cpuSmoothedC, double gpuSmoothedC, SafetyState s, out IReadOnlyList<string> warnings);
FanSource DutyPlanner.DefaultSource(FanChannel f); // name contains "CPU" → Cpu; else MaxCpuGpu (GPU fans too)
```
- [ ] **Step 1:** Validator tests: non-monotonic points raised to running max; points below stall raised to stall; missing 100%-at-FullAtC point added and anything above FullAtC set 100; each fix listed in `Fixes`.
- [ ] **Step 2:** Planner tests: Cpu source uses CPU temp; MaxCpuGpu = max of both evaluations; `CpuHot` → Cpu and MaxCpuGpu fans 100; `GpuHot` → Gpu + MaxCpuGpu fans 100; `SensorLost` → all 100; fan present in hardware but not in profile → `SafeDefault` + warning (Review Focus 4); non-controllable fans skipped.
- [ ] **Step 3:** Store tests in temp dir: round-trip profile and settings; missing file → null/defaults; corrupt JSON → null + no crash.
- [ ] **Step 4:** Run → FAIL. **Step 5:** Implement (smoothing is done by caller — Task 8). **Step 6:** Run → PASS. Commit.

### Task 6: Hardware backends (Sonnet; reads `docs/spike-results.md`)

**Files:** Create `src/PcMonitor.Hardware/PcMonitor.Hardware.csproj`, `LhmBackend.cs`, `NvGpuFans.cs`, `DryRunBackend.cs`.

**Interfaces:** Consumes `IHardwareBackend`. Produces `LhmBackend : IHardwareBackend` (ctor opens `Computer{IsCpuEnabled, IsGpuEnabled, IsMotherboardEnabled, IsControllerEnabled}`; CPU temp = "CPU Package"; GPU temp = "GPU Core"; fan ids = LHM sensor `Identifier.ToString()` of the Control sensor; `Controllable` from spike results / control mode; GPU fans via `NvGpuFans` when spike said yes, else `Controllable=false`). `DryRunBackend(IHardwareBackend inner, Action<string> log)` forwards `Read`, logs `SetDuty`/`RestoreDefault` instead of writing.
- [ ] **Step 1:** Implement both. **Step 2:** Manual run via HwProbe `backend-read` (add command): prints a `SensorSnapshot` each second for 10 s; values match HWiNFO/Task Manager roughly. **Step 3:** Manual: `backend-set <fanId> 50` then `backend-restore` — fan changes and returns. Commit.

### Task 7: Fan test + load test procedures (Sonnet)

**Files:** Create `Tests/FanTest.cs`, `Tests/LoadTest.cs` in Core + tests with `FakeBackend` and an injectable delay (`Func<TimeSpan,CancellationToken,Task> delay`).

**Interfaces:** Produces (uses `FanTestResult`/`LoadTestResult` from Task 4):
```csharp
Task<FanTestResult> FanTest.RunAsync(IHardwareBackend hw, FanChannel fan, IProgress<string> progress, CancellationToken ct);
  // steps 100,80,60,50,40,30,25,20,15,10 %, settle 4 s each, RPM read; stall = lowest step with RPM > 150 (+5% margin);
  // FixedSpeed = RPM varies < 10% across all steps. Ends with the tested fan at 100%; caller decides what next.
Task<LoadTestResult> LoadTest.RunAsync(IHardwareBackend hw, ICpuBurner burner, TimeSpan duration /*2 min*/, IProgress<string> progress, CancellationToken ct);
public interface ICpuBurner { void Start(); void Stop(); } // real impl: Environment.ProcessorCount threads of busy math, BelowNormal priority
```
- [ ] **Step 1:** Fan test tests: fake fan that spins only at ≥ 25% → stall 30 (25 + 5 margin, rounded up to a step); fake fixed-speed fan → `FixedSpeed=true`; other fans held at 100% during a fan's test; cancellation → all tested fans set 100%.
- [ ] **Step 2:** Load test tests: all controllable fans 100% at start; samples every 1 s; CPU reaches 90 → abort, burner stopped, `Aborted=true`, reason names CPU; GPU 83 same; burner always stopped (finally) incl. cancellation.
- [ ] **Step 3:** Run → FAIL. **Step 4:** Implement + `ThreadCpuBurner`. GPU stress only if spike found a trivial way; else none. **Step 5:** Run → PASS. Commit.

### Task 8: Auto-configurator + control loop + heartbeat (Sonnet)

**Files:** Create `Tests/AutoConfigurator.cs`, `Control/ControlLoop.cs` + tests.

**Interfaces:** Produces:
```csharp
public record AutoConfigResult(bool Ok, Profile? Proposed, IReadOnlyList<FanTestResult> FanTests,
    IReadOnlyList<string> Notes, string? Error);
Task<AutoConfigResult> AutoConfigurator.RunAsync(IProgress<string> progress, CancellationToken ct);
  // fan tests → load test → prompt → Ollama → parse → validate each curve → Profile (not saved; UI applies)
public sealed class ControlLoop : IDisposable { ControlLoop(IHardwareBackend hw, Func<Profile?> profile,
    Func<Settings> settings, string heartbeatPath, TimeProvider time);
    void Start(); void Stop(); event Action<SensorSnapshot, IReadOnlyDictionary<string,double>>? Ticked; }
  // 1 s tick: Read → SafetyOverride on raw temps → 5 s moving average → DutyPlanner → SetDuty; writes UTC ticks to heartbeat file;
  // Stop()/Dispose → RestoreDefault on every controllable fan. Any exception in a tick → all fans 100% for that tick, logged.
```
- [ ] **Step 1:** AutoConfigurator tests: Ollama failure → `Ok=false`, `Error` readable, no profile (Review Focus 2); fixed-speed fan → note telling owner to set PWM/DC in BIOS, excluded from curves; validator fixes surfaced in `Notes`.
- [ ] **Step 2:** ControlLoop tests with `FakeTimeProvider` (Microsoft.Extensions.TimeProvider.Testing): duties written each tick; heartbeat updated; CPU 60 → 100% same tick (not smoothed); Dispose restores defaults; null profile → SafeDefault curves.
- [ ] **Step 3:** Run → FAIL. **Step 4:** Implement. **Step 5:** Run → PASS. Commit.

### Task 9: Guard process (Sonnet)

**Files:** Create `src/PcMonitor.Guard/PcMonitor.Guard.csproj`, `Program.cs`, `GuardLogic.cs`; tests `tests/PcMonitor.Core.Tests/GuardLogicTests.cs` (GuardLogic lives in Core: `src/PcMonitor.Core/Control/GuardLogic.cs`).

**Interfaces:** Produces:
```csharp
public enum GuardAction { Wait, Restore, Exit }
GuardAction GuardLogic.Decide(bool appProcessAlive, DateTime? lastHeartbeatUtc, DateTime nowUtc, bool appExitedCleanly);
  // dead & !clean → Restore; alive but heartbeat older than 10 s → Restore; clean exit → Exit; else Wait
```
CLI: `PcMonitor.Guard.exe --pid <appPid> --heartbeat <path>`; polls every 2 s; on Restore: open `LhmBackend`, `RestoreDefault` all fans; if that throws → `SetDuty(100)` all; then exit. App writes `clean-exit` marker file before normal exit.
- [ ] **Step 1:** Tests for each `Decide` branch. **Step 2:** FAIL. **Step 3:** Implement. **Step 4:** PASS.
- [ ] **Step 5:** Manual: start app, kill it in Task Manager → fans return to BIOS within ~12 s. Commit.

### Task 10: Autostart (Sonnet)

**Files:** Create `src/PcMonitor.App/Autostart.cs`.

**Interfaces:** `Autostart.Install(string exePath)` / `Uninstall()` / `IsInstalled()` — shell out to `schtasks /Create /TN "PcMonitor" /TR "\"<exe>\" --tray" /SC ONLOGON /RL HIGHEST /F` and `/Delete /F`, `/Query`.
- [ ] **Step 1:** Implement; toggle in settings view (Task 11). **Step 2:** Manual: install, log off/on → app in tray, guard running. Commit.

### Task 11: WPF app (Sonnet + design-taste-frontend, app-screen run)

**Files:** Create `src/PcMonitor.App/` (`App.xaml`, `MainWindow.xaml`, `Views/DashboardView`, `Views/AutoConfigView`, `Views/SettingsView`, `ViewModels/*`, `app.manifest`).

**Interfaces:** Consumes everything above. On start: load settings and saved profile (re-applied via ControlLoop) → build `LhmBackend` (wrapped in `DryRunBackend` when `DryRun`) → launch Guard with own pid → start `ControlLoop` → tray icon. `--tray` starts minimized.
- [ ] **Step 1:** Run design-taste-frontend app-screen draw (`draw.mjs --app --kind dashboard`) and follow its sheet for the window.
- [ ] **Step 2:** Dashboard: CPU/GPU temp, load, clock; one row per fan (name, source, RPM, duty, controllable/fixed); 5-min ScottPlot temp chart. "DRY RUN" banner while dry-run on.
- [ ] **Step 3:** Auto-configure view: button → progress log (fan test, load test, asking Gemma) with Cancel; result: one chart per fan with curve + Gemma's reason + validator fixes + notes; **Apply** saves profile; **Discard** keeps old.
- [ ] **Step 4:** Settings: trigger/release °C, model name, Ollama URL, dry-run toggle, per-fan source override, autostart toggle.
- [ ] **Step 5:** Exit path: stop loop (restores defaults), write clean-exit marker, close guard.
- [ ] **Step 6:** Manual end-to-end on this PC with dry run on, then owner turns dry run off. Commit.

---

## Final gate

- `dotnet build -c Release` clean, `dotnet test` all pass.
- Whole-branch review (Opus) against spec + Review Focus.
- Run `/graphify` on the repo.
