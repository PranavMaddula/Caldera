# Caldera — implementation plan

**Target:** v1.0 operational release · Windows 11 x64 · C# / WinForms / .NET 10 LTS  
**Status:** not started  
**Authority:** [SPEC.md](SPEC.md); shared working rules in [AGENTS.md](AGENTS.md).

This is a practical build sequence, not a formal milestone qualification framework. Keep each phase small, build and test as work proceeds, and update the checklist with actual results. No mandatory PR reviews, CI pipeline, acceptance dossier or extensive test infrastructure.

## Phase 1 — Native launch spike

Goal: establish a repeatable launch of an existing Basalt installation before building the GUI.

- [ ] Inspect the Windows host, .NET 10 SDK, existing stable Basalt installation and available owner-selected `.basalt` models. Record the tested release and necessary executable, working directory, Python and PATH override conventions; keep private machine paths outside Git.
- [ ] If no usable engine exists, report the prerequisite. With owner approval, prepare a test installation separately using the installed release's official instructions. Do not write application provisioning code or download models.
- [ ] In an owner-approved GPU test window, launch with a temporary native configuration, throwaway API key file and available test port. Verify health versus loaded state, authenticated model discovery, native metrics and one small actual inference.
- [ ] Exercise native load/unload, lazy loading and a short idle-unload timeout. Confirm normal stop and GPU/resource release; capture any limitations. Check the CLI option precedence and actual response fields used by the spec. Native mock-engine mode may accelerate additional checks if straightforward.
- [ ] Document the verified manual launch and prerequisite guidance in the README. Clean up test-owned processes and temporary files; retain no credentials or private prompts in the repository.

**Result:** A known-working command/environment and enough real API evidence to implement the core. If the real engine cannot run, do not invent a passing result or build a custom workaround. Continue with independent offline work where useful.

## Phase 2 — Core operational application

Goal: start, observe and stop the real engine from a normal native desktop application.

- [ ] Create a minimal WinForms .NET 10 Windows x64 project with ordinary UI controls and a single app process. Keep the code organization straightforward (UI, settings/profiles, model enumeration, process control and API access); no speculative layers. Establish a clean, modern, coherent main-window layout early using SPEC.md §2: prioritize launch, status, connection and Stop; group related controls and keep advanced settings secondary. Review the running UI as the core is built.
- [ ] Implement local preferences, existing engine selection and launch environment, model library refresh/sorting, named GUI and JSON File profiles, native JSON generation and export, and optional profile totals persistence. Preserve external files, honor native config precedence and keep editor settings separate from the running launch.
- [ ] Implement start/stop/restart, native load/unload, process state and errors, basic port conflict handling, shared authenticated loopback API access, direct LAN endpoint information and native console links. Use standard .NET process APIs; keep Stop available during loading.
- [ ] Implement the core status display, one non-overlapping metrics poller and bounded in-memory stdout/stderr, including copy/save and exit errors. Ensure the UI remains responsive.
- [ ] Build and exercise ordinary workflows: model refresh, saved/unsaved profile behavior, missing files, invalid native options, JSON file pass-through, totals on/off, occupied port, selection of a different existing engine, authentication and stop/restart. Confirm Caldera never modifies the engine or imported config itself.

**Result:** A usable launcher that controls a real Basalt server and exposes its native API directly. Prioritize this working vertical slice before optional UI work.

## Phase 3 — Finish, validate and package

Goal: complete the practical v1.0 desktop experience and produce both manager-only packages.

- [ ] Implement available native telemetry, six 60-second in-memory sparklines, recent request summaries, session/native totals and simple performance/hardware details as specified. No new collectors for missing metrics.
- [ ] Implement plain-text Test Chat and the straightforward native token-counting/response controls. Use the native console for advanced or costly functionality.
- [ ] Add the approved desktop conveniences: profile favorites/notes and tray quick launches, native theme, optional startup and prevent-sleep, status icons/notifications, compact monitor, settings import/export, copyable launch/client details and folder shortcuts. Follow the spec for the full set and defaults; omit disproportionately complicated optional items and document why.
- [ ] Verify normal end-to-end operation on Windows using an existing model. Exercise launch with spaces in paths, profile switching, polling and chat cancellation, tray/exit, unavailable metrics, basic error handling and ordinary resource release. Check both UI themes and the no-autostart defaults. Perform a brief visual and usability pass against SPEC.md §2 at common window sizes and Windows display scaling: hierarchy, spacing, contrast, focus/tab order, unclipped controls, clear state feedback and the main launch/monitor/stop workflow. Use available UI automation when useful; inspect screenshots or the running app, and ask the owner for a brief visual check only if needed. Fix obvious issues before packaging.
- [ ] Publish one self-contained win-x64 folder build and package it as a ZIP and a per-user Inno Setup installer. Verify both start correctly, share app data, and do not bundle or alter Basalt. Check install/uninstall behavior without touching models or the external engine. Include applicable third-party notices and license/source obligations.
- [ ] Verify LAN inference from a separate device if accessible. Record tests not performed and known limitations; update the README with actual build/run steps, tested prerequisites, package instructions and current status. No public release or remote publication without authorization.

**Result:** A functional initial release with an existing Basalt installation, a useful desktop workflow and honest documentation of limitations. No requirement to deliver managed engine lifecycle or unsupported optional telemetry.

## Post-launch — explicitly deferred

Managed latest-stable installation and update checks, uv dependency provisioning, repair, cache cleanup, relocation and manager release checks may be designed after v1.0 is usable. Do not implement placeholder controls, general installers, ownership tracking or update infrastructure in the initial release. Revisit the then-current upstream packaging and requirements.

## Tracking progress

Update checkboxes as work is actually completed. Add a short dated note here only when a material result, deviation or blocker needs to survive between coding sessions. Keep normal test output local; do not add a separate status or qualification system.

- Initial state: specification and kickoff documentation prepared; no code or live Windows tests completed.
