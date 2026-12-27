# Prumo 0.4.0 — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add EPP=0 while a game runs, an ISLC-style memory clean when a game starts, and an in-app updater from GitHub releases.

**Architecture:** Engine-side tweaks live in `Core/Engine.cs` + `Core/PowerPlans.cs` + `Core/MemoryTools.cs`, configured by two new flags in `Core/Config.cs`. The updater is a standalone static class `Core/Updater.cs`; UI only calls it from the Ajustes page.

**Tech Stack:** C# 12, .NET 8 WPF, P/Invoke (powrprof, ntdll), System.Net.Http, System.IO.Compression.

**Spec:** `docs/superpowers/specs/2026-12-27-prumo-game-tweaks-updater-design.md`

## Global Constraints

- No external NuGet packages; UI text in pt-BR; help text via `<ui:Help>`.
- Engine never calls UI; config edits via `_engine.ConfigChanged()`.
- Never use PowerShell Set-Content on source files (UTF-8 accents).
- Commit as Samigor <142616928+iSamigor@users.noreply.github.com>.

## Review Focus

- Game is already running when Prumo starts: first tick must NOT trigger the game-start clean.
- EPP: Prumo killed/crashed with EPP=0 left on the plan → next start restores from `epp-before.txt`.
- EPP: user changes power plan from another place while game runs → restore still puts the right value back on the plan we changed.
- Updater: double instance — new exe must wait for old PID exit before taking the mutex.
- Updater: GitHub unreachable / asset missing / zip without Prumo.exe / install dir read-only → clear error, exe untouched (or `.old` rolled back).

---

### Task 1: Config + PowerPlans EPP read/write

**Files:** Modify `src/Prumo/Core/Config.cs`, `src/Prumo/Core/PowerPlans.cs`, `src/Prumo/Core/Native.cs`

**Interfaces:**
- Produces: `AppConfig.GameEppMaxPerformance` (bool), `SmartTrimSettings.CleanOnGameStart` (bool),
  `PowerPlans.GetAc(Guid scheme, Guid sub, Guid setting) -> uint?`, `PowerPlans.SetAc(Guid scheme, Guid sub, Guid setting, uint value) -> bool`.

- [ ] Add the two config properties and the P/Invoke `PowerReadACValueIndex`/`PowerWriteACValueIndex`; write+reactivate same scheme.
- [ ] Build (`dotnet build`) and commit.

### Task 2: Engine — EPP in game + clean on game start

**Files:** Modify `src/Prumo/Core/Engine.cs`, `src/Prumo/Core/MemoryTools.cs`

**Interfaces:**
- Consumes: Task 1.
- Produces: `MemoryTools.PurgeLowPriorityStandbyList() -> bool`; Engine behavior above.

- [ ] Add `PurgeLowPriorityStandbyList`.
- [ ] Engine: `_gameWasRunning` (bool?), `_eppOriginal/_eppScheme/_eppApplied`, state file `epp-before.txt`, crash recovery in `Start()`, restore in `Dispose()`.
- [ ] Engine: on false→true game transition enqueue game-start trim + low-priority purge (skip first tick).
- [ ] Build and commit.

### Task 3: Updater core

**Files:** Create `src/Prumo/Core/Updater.cs`

**Interfaces:**
- Produces: `Updater.Current`, `Updater.CheckAsync()`, `Updater.ParseRelease(string json, Version current)`, `Updater.ParseVersion(string tag)`, `Updater.ApplyUpdate(string zipPath, string exePath)`, `Updater.RestartInto(string exe, int oldPid)`, `Updater.CleanupOldExe(string exePath)`.

- [ ] Implement parse/compare, HTTP check, zip extract + swap with rollback, restart with `--update-wait`.
- [ ] Verify pure functions with a throwaway console project referencing the file (parse v0.4.0 > 0.3.0, equal, asset pick, bad tag).
- [ ] Build and commit.

### Task 4: App wiring + UI (Ajustes > Atualizações, Desempenho checkboxes)

**Files:** Modify `src/Prumo/App.xaml.cs`, `src/Prumo/UI/MainWindow.xaml`, `src/Prumo/UI/MainWindow.xaml.cs`, `src/Prumo/Tray.cs`, `src/Prumo/Prumo.csproj` (Version 0.4.0), `README.md`

- [ ] `--update-wait <pid>` + old exe cleanup + auto-check (log + tray balloon once per version).
- [ ] Desempenho page: `TrimOnGameStart` checkbox in SmartTrim card; new card `GameEpp` with Help.
- [ ] Ajustes page: "Atualizações" card with version text, check button, install button, status.
- [ ] `EnableGameBoost` also enables both new flags.
- [ ] Build, commit, tag, release script `tools/release.ps1`, publish release, install elevated, verify in test copy first.
