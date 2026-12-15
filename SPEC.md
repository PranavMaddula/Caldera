# Caldera — Design Specification

**Lightweight desktop control for Basalt.**

**Version:** 1.0 scope, also current for releases 1.1 (interface refinement) and 1.2 (optimization and fixes, small additions in 1.2.1, fixes from a code review in 1.2.2)  
**Date:** 2026-12-14 (final operational-scope review)  
**Platform:** Windows 11 x64 only; NVIDIA hardware supported by Basalt.  
**Reference PC:** RTX 5080 (16 GB VRAM), Ryzen 7 9800X3D, 32 GB DDR5; primary gaming PC.  
**Stack:** C# / WinForms / .NET 10 LTS. **License:** GPL-3.0.  
**Development:** Claude Code, primarily on the owner's Windows PC.

## 1. Product and engineering principles

Caldera is a small native desktop wrapper around the official, unmodified Basalt inference engine. It makes configuration, launching, stopping, and monitoring an existing Basalt installation convenient for personal homelab use. It is not an enterprise application.

- Basalt owns inference, model loading, idle unloading, scheduling, configuration validation and API serving. External clients connect directly to Basalt; the manager is never in their request path.
- The owner supplies a working Basalt installation and its prerequisites. Windows and .NET provide desktop integration and process management. The initial manager never installs, updates, repairs, moves or deletes engine files or dependencies.
- Use upstream functionality, standard controls and the simplest reasonable implementation. Show failures and allow manual retry. No elaborate recovery or compatibility layers.
- Core requirements are selecting an existing Basalt installation, local model selection and profiles, launch/stop/restart and native model load/unload, direct authenticated LAN access, basic status/metrics/logs, rolling telemetry sparklines where native values exist, and both distribution formats. Approved convenience features in later sections should be implemented when straightforward; if unsupported or disproportionately costly, omit them and record the reason. Do not build alternative subsystems to satisfy them.

Deferred until after the first operational release: managed engine installation, dependency provisioning, reinstall/repair, dependency cache cleanup, and installation relocation/cleanup. See §10.

Out of scope: additional inference engines, engine forks, model downloads or online discovery, model conversion or modification, automatic tuning, custom benchmarks, proxy/gateway, embedded browser, coding agents, database, background service, before-login execution, game detection or resource arbitration, version selection, rollback, automatic application updating, custom dependency lockfiles, comprehensive compatibility matrices, enterprise security or recovery infrastructure, and persistent manager telemetry. Also excluded are usage reset, custom usage accounting, custom process-tree telemetry, separate diagnostic collectors, client-side timing instrumentation, raw JSON API testing, temporary keep-loaded overrides, hostname-based endpoints, separate API connection/smoke-test buttons, request history clearing, drag-and-drop, model search, custom keyboard shortcuts (except Ctrl+S to save a profile), dashboard screenshot/freeze, profile comparison, desktop profile shortcuts and performance-snapshot export.

## 2. Desktop experience and defaults

Use one main WinForms window, standard controls, and ordinary resizable layout. Exact layout is left to implementation, subject to the UX requirements below; no custom docking or styling framework. The dashboard includes existing engine location and status, model and profile selection, launch configuration, server controls, live status and metrics, copyable connection details, Chat, Open Basalt Console, Logs and Settings. Remember the last selected profile and window size/position (restore on a visible screen). The profile picker is in the top bar and the profile editor (GUI Builder or JSON File) has its own tab; the top bar shows when edits need a restart.

### UI design and usability (core release requirement)

Caldera is a desktop-first application: a modern, clean, cohesive and pleasant user experience is a core requirement, not optional polish. Favor a thoughtfully designed native Windows 11 application over a developer-oriented form full of controls. Keep the interface lightweight without sacrificing usability.

- Prioritize the main workflow: select a model/profile, start Basalt, see readiness and activity, copy connection details, and stop it. Keep critical status and Stop easy to find, including while loading. Make common actions obvious and keep advanced tuning, diagnostics and less-used settings progressively disclosed.
- Establish a consistent visual hierarchy, alignment, spacing, typography, control sizing and terminology. Use Title Case for names (headings, tabs, buttons, menus, links, field labels, table columns, statuses and window titles) and sentence case for explanations, hints, values and toggle descriptions. Group related controls, use readable labels and units, and balance telemetry density with whitespace. Use icons sparingly and label unfamiliar actions. Avoid visual clutter, decorative effects and unnecessary animation.
- Provide clear feedback for loading, busy, stopped, unloaded, error and unavailable states. Distinguish live, last-request and cumulative metrics. Use appropriate enabled/disabled states, explain failures in context, and never rely on color alone to communicate status. Keep the UI responsive during process, network and file operations.
- Support native System/Light/Dark appearance, readable contrast, standard keyboard navigation and focus indicators, accessible control names and sensible tab order. Handle normal Windows display scaling and resizing without clipped controls or overlapping text. Use the same design conventions throughout the main window, settings, chat and compact monitor.
- Design the main layout early and refine it while building; do not postpone usability until packaging. Inspect the running application (screenshots or direct visual review where available) in both themes and at common window sizes/DPI settings. Walk through the main tasks and correct obvious usability or presentation issues before release. Automated tests complement, not replace, visual review; a brief owner check is sufficient if the coding agent cannot inspect the UI.

Use standard WinForms layout containers, controls, native theme support and simple existing graph drawing. Do not introduce a browser runtime, third-party UI framework, extensive custom styling, elaborate design system or extra dependencies for appearance. If an optional feature crowds the main workflow, move it into an appropriate secondary view or omit it under §1. Visual quality is required; elaborate implementation is not.

### Defaults and desktop behavior

| Setting | Default |
|---|---|
| Start manager with Windows | Off |
| Start Basalt when manager opens | Off |
| Start minimized | Off |
| Close main window | Minimize to tray |
| Explicit Exit | Stop managed Basalt and exit |
| Basalt installation | Existing, user-selected installation; none selected initially |
| Engine installation | Not implemented |
| Check for a new Basalt release | On request; at startup only if enabled (off) |
| Model library discovery | Startup, folder selection, manual refresh only |
| GUI-built model loading | Immediate; optional lazy |
| GUI-built idle unload | 15 minutes; configurable or disabled |
| Other tuning | Upstream defaults unless specified |
| Bind address | Always `0.0.0.0`; no toggle |
| API port | 8080; configurable |
| API key | Generated once; persistent, editable |
| GUI-built usage totals persistence | Off; optional per profile |
| Manager file logging | Off; explicit export only |
| Prevent Windows sleep while running | Off |
| Appearance | System; optional Light/Dark |

Use native .NET 10 WinForms color modes (`Application.SetColorMode`: System, Classic, Dark) before creating forms. A theme change may require reopening the app. No custom dark-mode workarounds.

Tray menu: Open, Start last saved profile (shown by name), favorite profile quick launches, Stop Basalt, Stop Basalt and exit; console shortcut if convenient. Use a state-dependent icon, short tooltip (state and available VRAM/speed information), and native ready/error notifications when minimized. Optional compact always-on-top monitor uses the same metrics as the main window; no separate process or overlay. Quick-launch while running uses the ordinary restart flow, not a concurrent server. Startup options are independent and opt-in; use a normal per-user Startup shortcut for Windows login, not a scheduled service. Auto-start Basalt on manager launch uses the last saved usable profile and configured existing engine; tray quick-launch uses the explicitly chosen saved profile. If either is unavailable, stay stopped and show the problem; never install anything. Ordinary window close minimizes; explicit Exit and Windows session shutdown attempt normal cleanup instead.

Optional prevent-sleep uses `SetThreadExecutionState` with `ES_CONTINUOUS | ES_SYSTEM_REQUIRED` on the UI thread while the managed server runs, including unloaded state; clear on the same thread when stopped, disabled or exiting. Do not keep the display on, override deliberate sleep or modify system power settings. For gaming, use Stop (idle/manual unload alone may allow a remote request to load the model again).

## 3. Existing Basalt installation and launch environment

The initial release assumes the owner has installed and can run official Windows x64 Basalt separately. Prefer the current stable [jesdga95/basalt release](https://github.com/jesdga95/basalt/releases/latest). v0.7.3 is the verified baseline on the original review date, not a pinned version. Apart from the release check under Maintenance, the app makes no internet requests. It does not download engine assets, bundle uv, install Python/CUDA packages, repair dependencies, or manage versions. No installer/updater component in v1.0.

**Select engine:** On first use, choose the existing Basalt executable (`bin\basalt.exe` in the baseline archive). Save its absolute path globally; use its containing release root as the working directory (normally the parent of `bin`). Allow changing the location while stopped, with a working-directory override only if needed for an upstream layout. Check that the executable and working directory exist before launch. No directory import/copy, ownership markers, engine catalog or full installation validator. If the installation moves or is upgraded externally, reselect the executable if necessary. Show the chosen path and, where readily available from native output/metrics, the actual engine version; otherwise show N/A. While Basalt is stopped the version comes from `basalt.exe --version`.

**Launch environment:** Inherit the manager's ordinary Windows environment. Use Basalt's own Python environment discovery (e.g., the release-local `.venv` for v0.7.3). A Python override must be an existing executable; it does not install or repair Python. If required by the actual release, provide an optional explicit Python executable using its native `--python` option and optional additional PATH directories for CUDA/runtime DLLs, prepended to the launched child's inherited PATH in the listed order. Use absolute paths; do not modify the manager or system environment. Blank overrides leave upstream defaults intact. No interpreter installer, dependency scanner, automatic DLL search, global PATH edits or driver changes. Prefer the smallest setup that reproduces a known-working manual launch. Report missing runtime or dependency errors as-is; the owner resolves them outside the manager. Document the verified manual setup in the README, including any necessary launch overrides. uv may be used manually by the owner/Claude Code; it is not a runtime dependency of the manager.

**Maintenance:** Open Engine Folder and Open Application Data Folder; show available disk space and installation-folder size on demand only if straightforward. No cache cleanup or deletion of engine files, even when changing the selected installation. Never modify user configuration or model files. Basalt itself may write native files during normal operation. Manual updates to Basalt or the manager are performed outside the app; stop the server first. **Release check** (since 1.2.1): Settings asks GitHub for the latest stable Basalt release on request, or at startup if the user turned that on, compares version numbers and links to the release page. A newer one also shows beside the installed version while stopped; a failed startup check stays silent. No download, installation or check of Caldera's own releases.

## 4. Local models and launch profiles

One manually maintained library root. Discover `.basalt` files recursively on startup, library selection and Refresh Models only. Show filename/relative path and file size, with sorting by name, size and modified date. Open Model Library and Open Containing Folder. Skip inaccessible directories and reparse points. No file watcher, model header parser, download, remote discovery or modification/deletion of weights. The manager reads model files in place, regardless of engine location; it never deletes or moves them. Changing the library root does not rewrite saved profile paths; a saved profile remains usable if its absolute model path still exists. If the file is missing, reselect it.

Named profiles support create/save/save-as/duplicate/rename/delete/select, favorites and optional notes. Favorites appear first and in the tray. Remember selection; distinguish the selected editor from the actual running profile. Show pending changes/restart required by comparing editor values with the active launch, not with the last saved profile. No imported-file watcher. Changes apply on Start/Restart, not live. Save a new profile before its first launch so it has a stable ID. Thereafter Start/Restart uses the selected editor configuration (including visible unsaved GUI changes); tray launches use saved values only. Do not silently save unsaved tuning changes to a named profile. Keep the running launch file unchanged until the server stops. Do not delete the active profile while running; saving editor values only changes the profile definition, not the active launch file.

Two explicit modes, with no merging or synchronization:

### GUI Builder (default)

Select one local model. Expose common native settings: context size, KV cache type, RAM/VRAM reserves, speculative window (`spec`), lazy loading and idle unload. Default immediate load and 900-second idle unload; disable by omitting the timeout. Optional custom API model alias (otherwise upstream model identifier). Advanced section: parallel requests, single GPU index, n-gram (PLE) table storage, drafter selection, expert cache, conversation cache, resident expert budget, CPU workers, vision, reasoning effort (see §6), fit-max-tokens, minimum free VRAM before load, verbose logging/request summaries. Use upstream defaults (omit unset values); use native option names and units. No model-specific rules engine, memory planner or tuning wizard. Let Basalt reject unsupported values. Multi-GPU modes and other options not exposed in the builder can use JSON File mode; no multi-GPU planner. Reset GUI Settings to Upstream Defaults removes tuning overrides, including the convenience idle timeout; new profiles still default to 15 minutes. Preserve model selection and profile identity on reset.

Generate native version-2 JSON for the selected model with an absolute model path. View Generated JSON and Export Native JSON use editor values without overwriting the running file. Save the launch config when starting. Use a stable generated file per profile, not a new random file each launch. Copy Launch Command shows the actual/most recent launch command (or a clearly labeled preview using an existing exported config), including working directory and any explicit Python/PATH launch overrides; do not claim a bare executable command is self-contained. Reference the key file, not its contents.

**Usage totals:** optional switch, off by default. Off explicitly sets `server.totals-file` to `off`; on omits that key and delegates persistence to Basalt's sidecar next to the stable launch config. Counters belong to the profile's native file and may span tuning/model changes within that profile. Use a different profile for separate totals. Duplicate creates a new profile ID/file; rename preserves it. Turning persistence off does not delete previously saved counters. Persistence is best-effort as implemented by Basalt; forced process termination may lose the most recent unsaved counts. No reset or custom accounting; exporting native JSON preserves the option, with the exported file getting its own sidecar when enabled. Deleting a profile need not delete native totals files.

### JSON File mode

Use/Import JSON references an existing native Basalt config by absolute path. Pass the original file directly to Basalt; do not rewrite, copy, parse or validate its schema. Relative paths, comments and native options retain upstream semantics. Disable GUI tuning/model selection and GUI totals checkbox; show the path and Open/Edit File (opens the original in the user's external editor; the manager never writes it). External edits take effect on restart. Select/create a GUI profile to use the builder; no conversion. A missing config prompts the user to reselect it. Imported configs may contain native multi-model or other advanced settings: no multi-model manager, router or selector. Display the model Basalt reports; if a native model action or test chat target is ambiguous, delegate to the browser console. Imported config may change outside the manager; running state comes from the engine, not guesses about the current file.

**Exception to JSON authority:** global bind address, port and API key file are always passed as native CLI overrides. All other native settings (including totals persistence) are left to the imported config. Show this clearly in JSON mode. Do not implement a custom parser to enforce additional options.

## 5. Process lifecycle and networking

One managed server at a time. Launch upstream `basalt.exe serve --config <file>` from the release root with absolute config path, CLI overrides and the inherited environment plus any explicit launch overrides from §3. Use `ProcessStartInfo.ArgumentList`, `UseShellExecute = false`, `CreateNoWindow = true`, redirected async stdout/stderr and standard .NET process APIs; do not invoke a shell for ordinary launching. Use `Process.Kill(entireProcessTree: true)` with a short bounded wait for ordinary Stop/Exit; no custom graceful-shutdown protocol. Same stop path for Stop, Restart and Exit. Parent exit does not prove descendants have exited; verify normal resource release once in real Windows testing. No custom Job Objects, descendant tracking, crash recovery, reattachment or orphan cleanup. If rare failures leave processes, report visible errors and accept manual intervention. Never kill unrelated processes by executable name. Do not attach to a previously running server. Reject an already-listening port before launch using a simple local TCP listener check; let Basalt report bind errors, since a precheck cannot reserve the port. No separate port-test UI. Do not continue polling after the tracked parent exits, or start a replacement while the tracked process is still running after a failed Stop. Stop remains available during model loading and invalidates pending UI calls. Serialize lifecycle operations, but do not block Stop waiting for an inference/load HTTP response.

Show stopped, starting/loading, ready, unloaded/awaiting request, and error states. An HTTP listener is not necessarily a loaded model. Use native health/status fields. Basalt owns lazy/idle loading; no manager-side idle timers or request scheduling. Native Load/Unload call the corresponding endpoints using the registered model ID; show errors if busy/unsupported. Model unload can allow a future request to reload; Stop shuts down the server. Changes to model/profile require normal restart; imported native multi-model operation remains upstream.

**Networking:** one native listener, always `0.0.0.0`, configurable port (8080 default), no LAN toggle, proxy, split console listener, firewall automation, TLS or remote tunneling. Windows/user manages firewall and network access; this is for a trusted home network, not public exposure. The manager calls `127.0.0.1` directly, without a system HTTP proxy. LAN clients use the detected LAN IPv4 address (display a suitable address, not `0.0.0.0` as a client destination). Disable port/key and engine-path/environment edits and settings import while running; all controls refer to the active launch. No hostname-based URL feature.

Generate a persistent nonempty API key and use Basalt's `--api-key-file` for both local and LAN access. This is a simple manager default, not an upstream universal requirement. Key editable/copyable, stable across restarts, profiles and external engine updates; store in user app data, not literal command arguments or exported settings. Reject blank/whitespace-only or multiline keys. Avoid logging the key; no credential vault. Native HTTP is unencrypted, and authenticated clients have access to native management/monitoring as well as inference. Some routes such as health and the console page shell may be unauthenticated; no additional access controls.

Display local/LAN endpoint, OpenAI base `/v1`, Anthropic base as supported, and registered API model identifier. Copy individual/combined connection details, example cURL and PowerShell commands, OpenAI/Anthropic environment variables. Explicit clipboard actions can contain the key when labeled; ordinary logs must not. Show connectivity/authentication from existing polling, no separate test button. Open Basalt Console launches the loopback URL in default browser (native key/login flow); Open Native Request Monitor opens `/api-monitor` for v0.7.3. Open API Documentation links to upstream documentation for the installed release when known, otherwise the upstream documentation; use a native docs page only if actually supported. No embedded browser or duplicated console.

## 6. Monitoring, logs and Chat

**Telemetry:** one shared async polling loop, no overlapping requests. Poll native `/metrics` approximately once per second while either main dashboard or compact monitor is visible and Basalt is running; `/health` for startup/fallback. Request JSON from `/metrics` (not Prometheus text). Bounded HTTP timeouts for polling and model controls, separate from long-running chat; discard stale responses after Stop/Restart. Treat the native authentication failure separately from the model loading state. Render six 60-second sparklines (GPU utilization, VRAM, CPU, system RAM, prefill and generation throughput) with native drawing and fixed-size in-memory samples; reuse native history where convenient. Missing/stale data is N/A or a gap, not zero. Do not plot last-request throughput as current throughput. Slow the same loop to about five seconds when both views are hidden to support tray status/notifications; suspend graph drawing and sampling. Clear history on restart and either clear or show gaps after resuming. Stop polling when the server stops. No separate telemetry pipeline, SSE client, charting library, disk history or exports.

**Additional visibility:** use fields already available from the same snapshot: loading percentage and elapsed time, request phase, active/queued requests, context use, TTFT, prompt/generated/cached tokens, recent 10 request summaries, best speeds, expert residency (native counts/bytes only, not estimates extrapolated from the sampled expert map) and lookup hit rate (distinct), SSD spill warning, speculative acceptance and tokens per decode window, conversation cache stats, GPU temperature/power/clocks/throttle reason, PCIe traffic/link width/generation, disk reads, driver, available RAM/VRAM, idle time, model capabilities and effective settings. Use simple numbers/bars. Distinguish live from last-request and cumulative data. Windows commit and system CPU/RAM may use a simple built-in Windows reading if needed. Per-process CPU/RAM and individual slot details only if already directly provided by the shared snapshot. No custom process-tree accounting, extra collectors or recurring polling endpoints for optional metrics; in particular, do not add `/slots` polling merely to reproduce the console's detailed per-slot display. Omit unavailable metrics or show N/A, including a sparkline if no simple source exists. Show requested launch configuration separately from actual effective settings. Detailed diagnostics/transcripts stay in native console.

**Totals:** show native request and token counters and their native window, not a fabricated server uptime. GUI persistence policy is in §4; imported settings are respected. No usage reset, offsets, accounting database, history, or file rotation. Native counters may persist across restarts if enabled.

**Logs:** bounded in-memory text for engine stdout/stderr, last 1,000 lines plus a modest size cap. Clear, Copy, Save Logs to a user-selected text file; show last error, Copy Last Error and exit code. Native verbose/request-summary options only. No log framework, automatic file logging, rotation, tracing or separate prompt capture. Clear affects manager buffer only. Basalt can write its own native logs/cache/sidecars; this is not a guarantee of zero disk writes by upstream.

**Chat:** one temporary plain-text conversation, one request in flight, direct native OpenAI-compatible HTTP API. Send, Stop/Cancel, Clear, Regenerate last assistant reply, Copy response/conversation and explicit Save Conversation to Text; optional system prompt, reasoning effort, temperature and max output tokens. Omit unset options. Stream and show separate reasoning only if straightforward with actual native response; non-streaming is acceptable. Display native response usage/timings when directly available, no client-side timing reconstruction. Count Tokens uses native `/tokenize` on explicit request (send `parse_special: false` for literal text), for plain text only (not exact templated chat tokens); no per-keystroke calls or counting while unloaded. Sending can trigger lazy load. Use registered model ID; clear conversation on active profile/model change or restart. Bound transcript memory. Cancellation cancels client request, not a guarantee of immediate server cancellation. No raw JSON request interface, local tokenizer, Markdown renderer, attachments, saved chats, agents or benchmark implementation. If a chat convenience becomes complex, omit it and use Basalt's existing console instead.

**Reasoning levels:** Chat and the GUI Builder offer only levels that differ for the model, plus Default. Read them from the snapshot's `supported_efforts` and drop aliases by comparing the prompts `/apply-template` renders, once per run; fall back to the reported list. Remember them per model in `settings.json` (not in exports) so the GUI Builder can list them while stopped. Before a model's first run, offer Default and Off. Keep and mark a saved level that is not listed. No built-in table of models.

## 7. Storage, packaging and code reuse

One WinForms process using normal .NET APIs and minimal Windows interop. Suggested components: MainForm, settings/profile store, process supervisor, model scanner and Basalt API client. No DI framework, generic engine adapter, web server or manager Python backend.

```text
%LOCALAPPDATA%\Caldera\
    settings.json            # preferences; reasoning levels seen per model
    profiles.json
    api-key.txt
    launch\
        <profile-id>.json    # generated GUI config; native totals sidecar if enabled
```

Simple JSON, sensible defaults, useful errors for unreadable files. Save on explicit changes, not each poll. Export/import manager preferences and profile definitions/references only; exclude credentials, logs, telemetry, totals files and model files. Import may replace existing settings/profiles after confirmation while stopped. Retain the local API key and current engine selection/launch environment; change engine settings explicitly in Settings. Restored paths may need reselecting. A stable profile ID may retain its local native totals if restored; no custom reconciliation. A per-user single-instance mutex suffices; second launch may report existing instance. Use a simple temporary-file replace for saving settings/profiles where straightforward; no migration/recovery framework.

Publish the same self-contained `net10.0-windows` / `win-x64` folder build as extract-and-run ZIP and per-user Inno Setup installer (Start Menu, uninstall entry). These package **the manager only**, not Basalt, Python, uv or CUDA. No system .NET runtime prerequisite, trimming, Native AOT or single-file extraction tricks. Both use the same app data; ZIP is installation-free, not a separate portable data mode. Manual app updates require closing the manager and stopping Basalt before replacing binaries. Use a dedicated app install/extraction folder separate from the external engine and model library. Uninstall may leave manager app data for reinstall; never remove the external Basalt installation, its dependencies, user models or imported configs. No inference auto-start on install/uninstall, no required code signing for personal use.

Reuse individual functions/techniques from the GPL-3.0 [Strata & Basalt Inference Manager](https://github.com/Scroungey21/strata-basalt-inference-manager), especially `EngineProbe.py` (metrics) and `LiveMonitor.py` (simple display). `BasaltSetup.py` may inform manual setup or necessary launch-environment overrides; do not port its provisioning logic now. Prefer upstream Basalt web console source for exact metric meanings and model actions. [Clochan](https://github.com/mikedeblin/Clochan), [Plinth](https://github.com/Scorp1o117/plinth), [Strata](https://github.com/Niko1221/Strata) and [Basalt Win+GUI](https://github.com/mkajnar/basalt_win-GUI) are UI inspiration, not required dependencies. Keep GPL-3.0 attribution and corresponding source obligations when distributing; retain notices for any bundled third-party code. Basalt and its dependencies are externally installed, not redistributed with v1.0.

## 8. Development and practical testing

Claude Code runs on the reference Windows PC; automate normal build and testing directly using the shell, .NET CLI and short PowerShell smoke checks. No formal qualification gates, custom test framework, mandatory CI, benchmark harness or exhaustive failure testing. Work in small increments; record actual failures and deferred optional features.

1. **Technical spike:** confirm .NET SDK and an existing, manually working Basalt installation. If necessary, Claude Code can prepare a test installation outside the manager using upstream instructions and the owner's approval; do not implement provisioning in the application. Record the executable, release root and any Python/PATH overrides needed for a successful manual launch. Use an existing owner-selected local model (no downloads). Verify native health/metrics, a short authenticated inference, lazy loading and a short idle timeout, and ordinary process/resource release on stop.
2. **Core operational application:** implement engine selection, model refresh, GUI and JSON profiles, process controls, direct endpoint/key, console, logs and settings. Build frequently. Test generated native config (including totals off/on), imported config handling, path changes while stopped, native invalid-config errors, missing prerequisites and an occupied port. Confirm that changing the engine path leaves both installations untouched. No install/update/repair/relocation code or placeholder buttons.
3. **Finish and release:** add straightforward telemetry/chat/desktop conveniences, produce the manager-only ZIP and installer, and write README and license notices. Exercise normal operation using the existing engine, package startup and no-autostart defaults. Use existing Windows UI automation if practical; otherwise inspect GUI or ask owner for visual check. Basalt's native `mock-engine` option may be used for cheap non-GPU smoke checks if helpful; no custom mock service and no substitute for one real model run. Confirm remote LAN access from another device if accessible; same-PC LAN IP is not proof of firewall reachability. Report checks not performed. Ship the operational release independently of any future lifecycle management.

Testing must not overwrite existing user installs/configs/models, modify firewall or driver settings, or unexpectedly use the GPU while the owner is gaming. Use temporary test configs and a free test port where practical; short prompts and cleanup test-owned processes after tests. Confirm the PC is available before live inference tests. No live Windows/GPU execution was performed during the specification review. The unresolved technical items are the actual launch environment of the existing engine, ordinary process cleanup, native metrics/chat response fields and packaging on Windows; resolve by testing rather than extending the architecture.

## 9. Released Basalt integration reference

Baseline v0.7.3 as of 2026-12-14. This is an implementation aid, not a support matrix. Check the selected installation’s release tag when developing and use its actual interface; prefer the current stable release. Do not assume features present only on upstream `main` have shipped.

| Configuration location | Native keys (baseline) |
|---|---|
| Model entry | `model`, `alias`, `idle-unload` (seconds), `min-free-vram-mib`, `max-running`, `gpu` (single index in GUI), `vision`, `reasoning-effort`, `fit-max-tokens` |
| Engine | `max-context`, `kv`, `ram-reserve-mib`, `vram-reserve-mib`, `spec`, `drafter`, `expert-cache`, `ple-io`, `resident-budget-gib`, `conversation-cache-mib`, `pool-workers` |
| Server | `lazy`, `debug`, `request-lines`, `totals-file` |
| CLI overrides | `--host 0.0.0.0 --port <port> --api-key-file <path>` |

Use upstream option types/choices and units, omit unset keys, preserve meaningful explicit zero/false where accepted. `spec` is the speculative window (0/1 disables it); no competing toggle. `idle-sleep` is Linux-only in this release; not exposed. `min-free-vram-mib` guards loading an unloaded model, not a continuous VRAM limit. Basalt validates unsupported options.

Example GUI-generated JSON (illustrative, not a tuning recommendation):

```json
{
  "version": 2,
  "models": [{"model": "D:/Models/example.basalt", "alias": "basalt-local", "idle-unload": 900}],
  "server": {"totals-file": "off"}
}
```

| Native interface | Manager use |
|---|---|
| `GET /health` | Reachability, loaded/loading flags; HTTP 200 alone is not readiness or authentication proof |
| `GET /metrics` | Primary snapshot: `live`, `engine`, `hardware`, `history`, `requests`, `conversation`, `totals`, `best`, expert data when present |
| `GET /v1/models`, `GET /v1/status` | Registered ID and status if needed (not separate recurring metric collectors) |
| `POST /v1/load`, `POST /v1/unload` | Native model actions, body `{"model":"<registered ID>"}` |
| `POST /v1/chat/completions` | Chat |
| `POST /apply-template` | Rendered prompt per reasoning level, to find aliases; neither generates nor loads the model |
| `POST /tokenize` | `{"content":"<text>","parse_special":false}`; count returned token IDs |
| `/`, `/api-monitor` | Native browser console and request monitor |

Use `Authorization: Bearer <key>` for authenticated calls. Interpret fields only when present; see tagged `serve/web/app.js` and `serve/web/topbar.js` for actual native behavior. `/v1/unload` can return HTTP 200 without unloading (for example `status: "unsupported"` from the mock engine), so check `status`. Config files must be UTF-8 without a BOM. Do not invent API routes, derive unsupported metrics, or add fallback collectors. Native browser console remains the escape hatch for advanced use.

## 10. Post-launch roadmap (not v1.0 requirements)

Once the operational application is usable, consider adding a single managed installation workflow. Preserve the previously agreed direction: latest stable only; update checks at startup and on request; user-triggered install/update/reinstall while stopped; official Windows x64 release; uv for upstream dependencies; optional dedicated installation location; repair dependencies and clear the manager-owned cache; simple manual recovery without rollback. Delete a previous installation after successful relocation only when it was created and owned by that future manager workflow. Never delete or silently adopt an external installation selected in v1.0. Keep profiles, models and API keys independent of engine files. In-app manager release checking may also be added then; no automatic self-updater.

This is a roadmap, not an implementation contract. In v1.0 there is no install/update UI or disabled placeholder for these future features. Do not write lifecycle abstractions, build installers for Basalt, bundle uv, add ownership bookkeeping, perform network release checks or block the initial release in anticipation of these features. Revisit the current upstream packaging at that time rather than designing the future installer against v0.7.3.

### References

- Basalt: [latest release](https://github.com/jesdga95/basalt/releases/latest), [v0.7.3 platform requirements](https://github.com/jesdga95/basalt/blob/v0.7.3/docs/platforms.md), [configuration](https://github.com/jesdga95/basalt/blob/v0.7.3/docs/configuration/index.md), [running and metrics](https://github.com/jesdga95/basalt/blob/v0.7.3/docs/running.md), [HTTP routes](https://github.com/jesdga95/basalt/blob/v0.7.3/serve/handler.py), [server](https://github.com/jesdga95/basalt/blob/v0.7.3/serve/server.py), [totals](https://github.com/jesdga95/basalt/blob/v0.7.3/serve/totals.py), [native dashboard](https://github.com/jesdga95/basalt/blob/v0.7.3/serve/web/app.js), [model controls](https://github.com/jesdga95/basalt/blob/v0.7.3/serve/web/topbar.js).
- Manual setup / future lifecycle only — uv: [CLI](https://docs.astral.sh/uv/reference/cli/), [managed Python](https://docs.astral.sh/uv/concepts/python-versions/), [environment](https://docs.astral.sh/uv/reference/environment/), [storage](https://docs.astral.sh/uv/reference/storage/); NVIDIA wheels [CUDA runtime](https://pypi.org/project/nvidia-cuda-runtime/) and [cuBLAS](https://pypi.org/project/nvidia-cublas/).
- Microsoft: [.NET 10 WinForms](https://learn.microsoft.com/en-us/dotnet/desktop/winforms/whats-new/net100), [color mode](https://learn.microsoft.com/en-us/dotnet/api/system.windows.forms.application.setcolormode), [Process.Kill limitations](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.kill?view=net-10.0), [execution state](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-setthreadexecutionstate).
- Packaging: [Inno Setup](https://jrsoftware.org/isinfo.php). Reference application repositories are linked in §7.
