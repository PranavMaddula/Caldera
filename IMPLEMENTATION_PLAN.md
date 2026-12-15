# Caldera — implementation plan

**Target:** v1.0 operational release · Windows 11 x64 · C# / WinForms / .NET 10 LTS  
**Status:** Phases 1–3 implemented and packaged as 1.0.0, with three rounds of owner review applied. Released as v1.0 at the owner's request. Open: LAN check from another device and display scaling above 100% (see *Not tested*).  
**Authority:** [SPEC.md](SPEC.md); shared working rules in [AGENTS.md](AGENTS.md).

This is a practical build sequence, not a formal milestone qualification framework. Keep each phase small, build and test as work proceeds, and update the checklist with actual results. No mandatory PR reviews, CI pipeline, acceptance dossier or extensive test infrastructure.

## Phase 1 — Native launch spike

Goal: establish a repeatable launch of an existing Basalt installation before building the GUI.

- [x] Inspect the Windows host, .NET 10 SDK, existing stable Basalt installation and available owner-selected `.basalt` models. Record the tested release and necessary executable, working directory, Python and PATH override conventions; keep private machine paths outside Git.
- [x] If no usable engine exists, report the prerequisite. (Engine present; not needed.)
- [x] Launch the real model with a temporary native configuration, throwaway API key file and available test port. Verify health versus loaded state, authenticated model discovery, native metrics and one small actual inference. *(Gemma 4 12B, the owner's choice for testing.)*
- [x] Exercise native load/unload, lazy loading and a short idle-unload timeout against the real model; confirm VRAM release on stop.
- [x] Document the verified manual launch and prerequisite guidance in the README. Clean up test-owned processes and temporary files; retain no credentials or private prompts in the repository.

### Phase 1 findings (2026-12-14, Basalt v0.7.3)

- **.NET:** SDK 10.0.405 installed user-local (`%LOCALAPPDATA%\Microsoft\dotnet`, no PATH change). Use the full path or set `DOTNET_ROOT` for dev runs.
- **Launch:** `<root>\bin\basalt.exe serve --config <abs> --host 0.0.0.0 --port <p> --api-key-file <abs>` with working directory `<root>`. Basalt finds `<root>\.venv\Scripts\python.exe` on its own, so no `--python` is needed. Process tree: `basalt.exe` → `conhost.exe` + `python.exe` (venv launcher) → `python.exe`.
- **CUDA DLLs:** this install gets cudart/cuBLAS from the pip wheel dir `<root>\.venv\Lib\site-packages\nvidia\cu13\bin\x86_64`, which is not on the user or machine PATH. Without it `basalt.exe` exits at once with code `-1073741515` (0xC0000135) and prints nothing. Prepending it through Caldera's optional *Additional PATH directories* fixes this (verified). Caldera explains this exit code in plain words.
- **Config files:** a UTF-8 BOM is rejected (`not valid JSON: Unexpected UTF-8 BOM`). Write without a BOM (the .NET default).
- **Precedence:** a CLI `--port` overrides config `server.port` (verified). Unknown server keys are refused (`server.bogus: not a server option`, exit 2); bad value types give an argparse error, exit 2. When several `error:` lines are printed, the first is the specific cause and the last a summary (`no model passed its checks`), so Caldera shows the first. `--mock-engine` with `--config` skips model and engine-flag checks, so engine-key validation needs the real engine.
- **Occupied port:** Basalt exits 2 with `[server] error: port N is in use`. Caldera's pre-check catches this first.
- **Auth:** `/v1/*`, `/metrics`, `/tokenize` and `/v1/status` return 401 without the key. `/health`, `/` and `/api-monitor` are public.
- **API shapes:** `/health` has `loaded`, `loading`, `percent`, `model`, `max_context`. `/metrics` JSON has `engine`, `live.state` (`loading|reading|generating|unloaded|asleep|idle`), `live.load`, `requests[]`, `best`, `totals` (`since`, `requests`, `prompt`, `written`, …), `hardware` (`gpus[].util/mem_used/mem_total/temp/power/...`, `cpu`, `ram_used/ram_total`), `hardware_static` (driver, cuda) and `history` (`tok_s`, `prefill_tok_s_mean`, `gpus[].util/mem_used`, 60 samples; no CPU/RAM history), plus `models[]`. The model id is `models[].id` (the mock reports the file name). `/v1/unload` on the mock returns HTTP 200 with `status: "unsupported"`, so check the body. `/v1/load` blocks until loaded. Chat responses carry `usage` and `reasoning_content`; streaming sends `reasoning_content` deltas. The mock sends no `timings`. `/tokenize` → `{"tokens":[…]}`.
- **Totals:** `"totals-file": "off"` writes no sidecar. Omitting the key creates `<config>.totals.json` next to the config (verified).
- **Stop:** `Process.Kill(entireProcessTree: true)` ended all three descendants within about 20 ms and released the port (dev-time PID check only). Mock mode created no GPU compute context (the Basalt tree was absent from `nvidia-smi` compute apps; VRAM was unchanged within desktop noise).
- **Real model (Gemma 4 12B FP8, 13.4 GiB):** `/health` answers 503 `starting` for about 1.5 s, then reports loading; loaded after about 6 s. VRAM went from about 1.0 to 14.2 GiB. The process tree gains a second `basalt.exe` (the engine) under Python. `models[].id` is the name stored in the model file, and `engine.version`/`engine.commit` are present.
- **Real load control:** unload returned VRAM to baseline and load took about 4 s. With `lazy` and `idle-unload: 20`, the first request loaded the model and it unloaded about 21 s after going idle. Stop released VRAM and the port with no process left.
- **Real chat:** replies carry `usage` and a `timings` object; streams send `reasoning_content` then `content` deltas, `: keep-alive` comments, and `timings` and `usage` in the last chunks. Closing the stream makes Basalt record the request as `cancel`.

**Result:** A known-working command/environment and enough real API evidence to implement the core. If the real engine cannot run, do not invent a passing result or build a custom workaround. Continue with independent offline work where useful.

## Phase 2 — Core operational application

Goal: start, observe and stop the real engine from a normal native desktop application.

- [x] Create a minimal WinForms .NET 10 Windows x64 project with ordinary UI controls and a single app process. Keep the code organization straightforward (UI, settings/profiles, model enumeration, process control and API access); no speculative layers. Establish a clean, modern, coherent main-window layout early using SPEC.md §2: prioritize launch, status, connection and Stop; group related controls and keep advanced settings secondary. Review the running UI as the core is built.
- [x] Implement local preferences, existing engine selection and launch environment, model library refresh/sorting, named GUI and JSON File profiles, native JSON generation and export, and optional profile totals persistence. Preserve external files, honor native config precedence and keep editor settings separate from the running launch.
- [x] Implement start/stop/restart, native load/unload, process state and errors, basic port conflict handling, shared authenticated loopback API access, direct LAN endpoint information and native console links. Use standard .NET process APIs; keep Stop available during loading.
- [x] Implement the core status display, one non-overlapping metrics poller and bounded in-memory stdout/stderr, including copy/save and exit errors. Ensure the UI remains responsive.
- [x] Build and exercise ordinary workflows: model refresh, saved/unsaved profile behavior, missing files, invalid native options, JSON file pass-through, totals on/off, occupied port, selection of a different existing engine, authentication and stop/restart. Confirm Caldera never modifies the engine or imported config itself.

**Result:** A usable launcher that controls a real Basalt server and exposes its native API directly. Prioritize this working vertical slice before optional UI work.

## Phase 3 — Finish, validate and package

Goal: complete the practical v1.0 desktop experience and produce both manager-only packages.

- [x] Implement available native telemetry, six 60-second in-memory sparklines, recent request summaries, session/native totals and simple performance/hardware details as specified. No new collectors for missing metrics.
- [x] Implement the plain-text Chat and the straightforward native token-counting/response controls. Use the native console for advanced or costly functionality.
- [x] Add the approved desktop conveniences: profile favorites/notes and tray quick launches, native theme, optional startup and prevent-sleep, status icons/notifications, compact monitor, settings import/export, copyable launch/client details and folder shortcuts. Follow the spec for the full set and defaults; omit disproportionately complicated optional items and document why.
- [x] Verify normal end-to-end operation on Windows using an existing model. Exercise launch with spaces in paths, profile switching, polling and chat cancellation, tray/exit, unavailable metrics, basic error handling and ordinary resource release. Check both UI themes and the no-autostart defaults. Perform a brief visual and usability pass against SPEC.md §2 at common window sizes and Windows display scaling: hierarchy, spacing, contrast, focus/tab order, unclipped controls, clear state feedback and the main launch/monitor/stop workflow. Use available UI automation when useful; inspect screenshots or the running app, and ask the owner for a brief visual check only if needed. Fix obvious issues before packaging.
- [x] Publish one self-contained win-x64 folder build and package it as a ZIP and a per-user Inno Setup installer. Verify both start correctly, share app data, and do not bundle or alter Basalt. Check install/uninstall behavior without touching models or the external engine. Include applicable third-party notices and license/source obligations.
- [ ] **LAN check open: no second device was available.** Verify LAN inference from a separate device if accessible. Record tests not performed and known limitations; update the README with actual build/run steps, tested prerequisites, package instructions and current status. No public release or remote publication without authorization.

**Result:** A functional initial release with an existing Basalt installation, a useful desktop workflow and honest documentation of limitations. No requirement to deliver managed engine lifecycle or unsupported optional telemetry.

## Post-launch — explicitly deferred

Managed latest-stable installation and update checks, uv dependency provisioning, repair, cache cleanup, relocation and manager release checks may be designed after v1.0 is usable. Do not implement placeholder controls, general installers, ownership tracking or update infrastructure in the initial release. Revisit the then-current upstream packaging and requirements.

## Tracking progress

Update checkboxes as work is actually completed. Add a short dated note here only when a material result, deviation or blocker needs to survive between coding sessions. Keep normal test output local; do not add a separate status or qualification system.

- Initial state: specification and kickoff documentation prepared; no code or live Windows tests completed.

### 2026-12-14 — v1.0 feature work and packages

**Exercised through the UI on the real engine (Gemma 4 12B):** start, stop, restart, unload/load; GUI and JSON File profiles (the JSON file's hash was unchanged, and `--port` overrode its port); a rejected KV type showing Basalt's own message; totals off (no sidecar) and on (sidecar beside the launch config); chat send, stop, regenerate, clear, token count, and a send that reloaded an unloaded model; details view and compact monitor; version display.

**With the mock engine or no engine:** occupied port, missing model, minimized start with automatic Basalt start, Exit while running, both themes, 1240×820 and the 1000×680 minimum size.

**Packages:** the self-contained ZIP ran from a path with spaces without .NET being set up. The installer installed per user, did not start anything, refused to run while Caldera was open, shared app data with the ZIP build, and uninstalled cleanly while leaving app data. The engine and model folders had no changed files.

**Not tested:**
- LAN access from another device, and Windows Firewall behavior.
- Display scaling other than this PC's current setting.
- SSD spill in Metrics has not been seen with a real value: `Qwen4-35B-A3B` (32 GiB) fitted in VRAM and RAM when it was run with 1.1.0 (see v1.1).
- An actual Windows sign-in with the Startup shortcut, and whether the PC really stays awake with that option on.
- Export/Import Preferences through the file dialogs (the logic has unit tests).

**Deviations and omissions:**
- Disk space and installation folder size are not shown (optional in the spec, §3); the folder shortcuts cover it.
- Buttons are self-painted, because the .NET 10 dark mode draws white outlines on flat buttons. No UI framework was added.
- Idle time is not shown: the v0.7.3 snapshot has no such field.
- The GUI offers every native KV type; Basalt rejects those a model does not support.

### 2026-12-14 — owner review, first round

- The profile picker moved to the top bar and the editor to a **Profile** tab. Because the editor is no longer always visible, **Restart** turns into **Restart to apply** and the tab shows a dot when edits are pending.
- The Basalt version is read with `basalt.exe --version` at startup and after Settings changes, so it shows while stopped (about 0.1 s, no GPU use). It needs the same PATH addition as a launch; without it no version is shown.
- Lazy loading is a switch. Text fields and drop-downs share one height, border and inner spacing. Tables use one left-aligned layout without column dividers. "Test chat" is now "Chat". The compact monitor has a standard close button.
- Minimum window width is now 1080, so the top bar fits while running with pending changes.
- Minimize goes to the taskbar and close goes to the notification area, as specified in SPEC.md §2.

### 2026-12-14 — owner review, second round

- Tabs are now Overview, Metrics (formerly Details), Chat, Profile, Models, Logs.
- Switching tabs was slow and flickered. Each field re-arranged its whole page when a tab appeared, transparent backgrounds made every control redraw the card behind it, and a forced repaint added in the first round made it worse. Controls now have solid backgrounds, layout runs once per switch, and the forced repaint is gone. Time until the window is idle again, at 1240×820 with the mock engine: Overview 75 → 16 ms, Metrics 73 → 17 ms, Profile 115 → 24 ms, others about 10 ms.
- The chat's reasoning list comes from `models[0].reasoning.supported_efforts`. `none` means thinking off; Gemma 4 reports only that, so it offers Default and Off.

### 2026-12-14 — owner review, third round

- `supported_efforts` includes aliases. For Qwen4-35B-A3B it lists six values, but medium renders the same prompt as high, and xhigh the same as max. Once per run Caldera asks `/apply-template` to render each level (no generation, no model load) and offers only those that differ: Off, Low, High, Max.
- The Profile tab uses the same levels, remembered per model in `settings.json` after its first run. Before that it offers Default and Off with a note. A saved level that is not separate for the model stays selected and is marked. JSON File profiles do not record levels, since Caldera does not read their model path.
- "PLE storage" is now "N-gram table" with SSD and RAM choices. Basalt skips `ple-io` for Gemma 4 and logs that; the RAM choice has not been run with Qwen4-35B-A3B.

### 2026-12-14 — v1.1, interface refinement

No new features; the scope of SPEC.md is unchanged.

- **Layout:** status is on the left of the top bar and the actions on the right. A stopped Overview shows what Start would launch instead of empty tiles. Metrics puts requested and active settings side by side. Chat's input grows with the message, and its buttons appear with a conversation. Profile gained **Discard** and Ctrl+S to save; idle unload, usage totals and flags are switches. The minimum window is 1000×640.
- **Feedback:** the status is in a box tinted by state, with a progress line along its bottom edge while a model loads, Settings shows Caldera's version, short confirmations in the tab row, one setup step at a time on a new PC. Menus and message windows follow the theme, and their buttons name the action. Opening Caldera again shows the running window.
- **Logs and Chat** add only new text, so scrolling back and selecting are not disturbed.
- **Fixed from 1.0:** fixed sizes did not scale with the display; choosing Save with an invalid value while switching profiles lost the edits, and exiting lost them without asking; **Restart** stopped Basalt before noticing invalid values; a new or "Save as" profile was not remembered as the last one; scrolling a page could change a drop-down under the pointer.
- **Resources, 1.0 → 1.1** (self-contained builds, stopped): window ready 1.35 → 0.93 s, private memory 69 → 31 MB. Adding rows to a card arranges the whole page each time, so such updates go through `Ui.Batch`. ReadyToRun gained only about 3% more and is not used.

**Exercised:** both themes at 1240×820 and 1000×640; first run; occupied port; invalid values; close to the notification area; a real Gemma 4 12B run (load, stream, stop, scroll back while streaming, unload, stop, VRAM released). 150% scaling was emulated in a scratch copy, because this PC runs at 100%.

**1.1.0 packages:** the installer upgraded 1.0.0 in place, refused to run while Caldera was open, and uninstalled cleanly. The portable ZIP ran Gemma 4 12B from a path with spaces: load, chat, stop an answer, unload, reload, stop.

**Qwen4-35B-A3B NVFP4 (32 GiB) on 1.1.0, RTX 5080 with 32 GB RAM, 2026-12-14:** int8 KV, 8K and 32K context, N-gram table on SSD. Load (25 s the first time, about 12 s or less after), chat with and without reasoning (243 to 326 t/s), stop an answer, unload, reload, restart, lazy load, idle unload and stop all worked, and VRAM was released each time. Metrics showed 6,218 of 10,240 experts in VRAM and no SSD spill. Windows grew the page file by up to about 9 GiB on its own, and free commit fell as low as 0.06 GiB for a moment, so a small fixed page file may stop this model from loading. Long prompts, images and the RAM choice for the N-gram table were not run.

**Not tested:** real display scaling or mixed-scale monitors. The open items listed under v1.0 still apply.

### 2026-12-15 — v1.2, optimization and fixes

No new features. Full read of the code, then measurement of the published builds with the mock engine.

| | 1.1.0 | 1.2.0 |
|---|---|---|
| Start until the window is ready | 0.92 s | 0.42 s |
| Private memory, in the tray after visiting the pages | 54 MB | 19 MB |
| Metrics page, work per poll | 20–38 ms | about 1 ms |
| CPU time of the same scripted run (about 2.5 min) | 4.5 s | 1.8 s |
| Application folder | 119 MB | 110 MB |

- **Where it came from:** labels remember their measured sizes, because nested tables ask for them many times per layout; Metrics updates go through `Ui.Batch` on every poll; theme colors are read once; network adapters are listed only at startup and on a change; the Logs timer runs only on that page. By default .NET lets garbage grow to about the CPU's L3 cache size (96 MB on this PC). There is no config setting for that limit, so the poll loop collects after 16 MB of new data, and once when the window is hidden. `TieredPGO` and the background GC are off. ReadyToRun still gains too little to use.
- **Fixed, reproduced on 1.1.0 first:**
  - Answering **Save** while switching profiles left the picker on the old profile while **Start** used the new one, and the question could open twice.
  - **Stop** during a manual model load opened a .NET error window.
  - With the CUDA folder missing, Windows held `basalt.exe` behind its own message box, so Caldera stayed at "Starting". Caldera now sets `SEM_FAILCRITICALERRORS`, which Basalt inherits; it exits at once and Caldera explains the code.
  - A damaged `profiles.json` was replaced by defaults at startup. A file that is only locked now stops the start instead.
  - A maximized window came back at normal size after being minimized.
- **Fixed from reading the code:** races when Basalt exits during a start, or when two stops overlap; a late exit could drop a newer process; an unusual reply ended polling; a long conversation could be trimmed to start with an answer; Save as dropped rejected values silently; an older model scan could replace a newer one; returning from the tray showed figures up to 5 s old; unexpected errors now give one message and `error.txt`.
- **Security:** copied API keys stay out of the clipboard history and cloud sync; a config path that is not `.json` opens in Notepad and is never run; HTTP redirects are not followed; Windows DLLs are loaded from System32 only; settings are flushed to disk before they replace the old file.

- **Owner feedback:** Title Case for all names in the interface; the rule is in SPEC.md §2. Checked on every page in both themes, at 1000×640 too.

**Exercised:** 30 unit tests. Gemma 4 12B: stop while starting, chat, stop an answer, unload, stop during a load, reload, restart, VRAM released each time. Mock engine: the fixes above, nine instant exits in a row, all pages in the light theme at 1240×820 and 1000×640, Settings, compact monitor.

**Not exercised:** trimming a conversation of more than 400,000 characters, the Notepad path, the error message for an unexpected failure and Qwen4-35B-A3B on 1.2.

**1.2.0 packages:** the installer upgraded 1.1.0 in place, refused to run while Caldera was open, and uninstalled cleanly. The portable ZIP ran Gemma 4 12B from a path with spaces: load, chat, stop an answer, unload, load, stop.

## v1.2.1 — small additions

- **New Profile** on the Models tab: creates a profile with default settings for the selected model, named after its file, and opens it. Unsaved edits are asked about first.
- **Basalt Updates** in Settings: **Check Now**, and an opt-in check at startup (off). It reads the latest release's version from GitHub, sends nothing about the user or the installation, and downloads nothing. Caldera's own releases are not checked, because its repository is private.
- **Keyboard focus:** after loading or unloading a model nothing had the focus, so the profile picker took it the next time the window was activated, and an arrow key would switch profiles. The current tab now takes it. The same goes for leaving a page through one of its own buttons, such as **Use in Profile**: the hidden button kept the focus and still reacted to Space and Enter. Both reproduced first.

**Exercised:** 35 unit tests. Mock engine: new profiles (also a second one for the same model, and with unsaved edits saved or cancelled), focus on start, restart and stop, and the release check against a local stand-in for a newer release and for no connection. The real GitHub answer (0.7.3, up to date). Gemma 4 12B: focus on unload and load. Every page in both themes at 1000×640, Settings while running, an 80-character model name. Start time, memory and CPU are the same as 1.2.0.

**1.2.1 packages:** the installer upgraded 1.2.0 in place, refused to run while Caldera was open, and uninstalled cleanly. The portable ZIP ran Gemma 4 12B from a path with spaces: load, chat, stop an answer, unload, load, stop.

## v1.2.2 — fixes from a code review

An outside review (issue #1) was checked against the code and the spec before anything was changed.

- **Crash, then a quick restart:** a child that outlives a crashed `basalt.exe` delays the report of its exit by up to 2 s. If a new process was already running, Caldera took the report for that one and stopped it. Reproduced first; a unit test covers it.
- **Numbers:** `NaN`, `Infinity` and values too large for a number are refused in Resident Budget and Chat's Temperature. In Chat they had left the button on **Stop**.
- **Reasoning levels:** Chat sends a level only while the running model offers levels. A failed check no longer replaces the levels saved by an earlier run.
- **Logs** show the exit code and **Copy Last Error** for every unexpected exit, also when Basalt printed no error.
- **Settings and import:** the working directory and the Python override must be absolute paths; an import without a usable profile is refused; copied examples work with quotes in a custom API key.
- **Tray:** the Start item names its profile. Nothing can be started while Settings or a question is open, and the console item is off while Basalt is stopped.
- **Chat:** Esc stops the answer from anywhere on the page.

**Not changed:** table heights at more than 100% scaling are not scaled twice (checked with an emulated 150%); Basalt's request IDs are always text; no further handling of crashed processes, as SPEC.md §5 rules it out.

**Exercised:** 38 unit tests. They cover the restart race, the import and a failed level check. Mock engine: numbers, Logs after an unexpected exit, Settings paths, copied examples, tray menu, with no unexpected errors. Gemma 4 12B: load, chat, Esc from the tab strip, the conversation and the message box, Basalt ended from outside and started again, stop, VRAM released.

**Not exercised:** switching to a model without reasoning levels, and a real crash that leaves a child process.

**1.2.2 packages:** the installer upgraded 1.2.1 in place, refused to run while Caldera was open, and uninstalled cleanly. The portable ZIP ran Gemma 4 12B from a path with spaces: load, chat, stop an answer with Esc, unload, load, stop.
