# Caldera

**Lightweight desktop control for Basalt.**

A small native Windows desktop application for launching, configuring and monitoring an existing [Basalt](https://github.com/jesdga95/basalt) inference installation. Save repeatable model profiles, see what the engine is doing and serve local or homelab clients directly through Basalt's native API.

**Caldera is the control panel. Basalt is the inference engine. Clients connect directly to Basalt.**

> [!NOTE]
> **Status: 1.2.2.** Download the installer or the portable ZIP from [Releases](https://github.com/PranavMaddula/Caldera/releases/latest). It has been exercised on one Windows 11 PC (RTX 5080) with Basalt v0.7.3, running inference with two real models (Gemma 4 12B and Qwen4-35B-A3B). Access from another LAN device has not been tested, and display scaling above 100% only by emulation at 150%.

[Why](#why-this-project) · [Capabilities](#capabilities) · [Architecture](#architecture) · [Getting started](#getting-started) · [Security and limitations](#security-and-limitations) · [Roadmap](#roadmap) · [Documentation](#documentation)

## Why this project?

Basalt already provides an inference engine, native API, model lifecycle controls and a capable web console. Caldera makes common operations more convenient without replacing any of those systems.

It is intended for a personal Windows gaming PC or homelab inference node: start a model when needed, inspect performance, copy connection details for clients such as Rakazo or Bifrost, and stop the engine before gaming. No extra service, proxy, model downloader or browser runtime is required.

## Capabilities

| Capability | Behavior |
| --- | --- |
| Existing Basalt installation | Select an existing executable; optionally specify its working directory, Python executable and child PATH overrides. Check GitHub for a newer Basalt release, on request or at startup; updating stays manual. |
| Local model library | Refresh and sort local `.basalt` files without moving or modifying them. Create a profile for a model in one click. |
| Launch profiles | GUI-generated native JSON or an existing JSON file; named profiles, favorites, notes and optional native usage persistence. Less common options, such as where the n-gram table is kept, are under Advanced. |
| Model and server controls | Start, stop, restart, native load/unload, optional lazy loading and idle unloading. |
| Direct API | One native LAN listener, configurable port, persistent API key, copyable connection information and client examples. |
| Live dashboard | Engine state, resource usage, request activity, throughput and rolling 60-second sparklines from native metrics. A Metrics tab adds recent requests, hardware and active engine settings. |
| Diagnostics | In-memory engine output, manual log export, native errors and shortcuts to Basalt's console and request monitor. |
| Chat | Temporary plain-text conversation with streamed replies (Enter sends, Shift+Enter adds a line, Esc stops), separate reasoning, native token counting and response statistics. |
| Reasoning effort | Chat and profiles offer only the levels that make a difference for the model, as reported by Basalt. A profile lists them after the model has been started once. |
| Desktop integration | Tray controls, favorite launches, compact always-on-top monitor, System/Light/Dark themes, preference export/import, and opt-in startup and keep-awake settings. |
| Distribution | Self-contained portable Windows x64 ZIP and per-user installer, containing Caldera only. |

Optional conveniences are best-effort. Where Basalt does not expose a capability, Caldera may show N/A or delegate to the native console rather than implement another subsystem.

## Architecture

One C# WinForms process starts a user-selected Basalt executable and reads its native APIs. Profiles and preferences live in local JSON; short telemetry histories and logs remain in memory. Caldera neither serves inference nor forwards external requests.

```mermaid
flowchart TB
    OWNER["Desktop user"] --> UI
    subgraph PC["Windows 11 PC"]
        subgraph CALDERA["Caldera · WinForms"]
            UI["Dashboard · profiles · tray · chat"]
            STORE["Local JSON preferences and profiles"]
            PROC["Native process controls"]
            API["Basalt HTTP client · shared telemetry"]
            UI <--> STORE
            UI --> PROC
            UI <--> API
        end
        B["Existing Basalt installation"]
        M["User-managed local models"]
        PROC -->|"Launch / stop"| B
        API <-->|"Loopback HTTP"| B
        B --> M
    end
    CLIENT["LAN clients · Rakazo · Bifrost"] <-->|"Native HTTP + API key"| B
    BROWSER["Default browser · Basalt console"] <--> B
```

**Stack:** C# · WinForms · .NET 10 LTS · System.Text.Json · HttpClient · standard .NET process APIs · Inno Setup.

## Getting started

### Prerequisites

- Windows 11 x64 and NVIDIA hardware supported by Basalt.
- An independently installed, working [stable Windows x64 Basalt release](https://github.com/jesdga95/basalt/releases/latest), with its required driver, Python and runtime libraries. Follow the documentation for that release.
- At least one compatible local `.basalt` model.
- For development: the .NET 10 SDK. Inno Setup 6 is required only for building the installer.

The packaged application needs no separate .NET installation.

### First run

1. Run the installer (per user, no administrator rights), or extract the portable ZIP into its own folder and open `Caldera.exe`. The files are not code-signed, so Windows SmartScreen may warn about them.
2. Choose `bin\basalt.exe` in your Basalt release. Add launch overrides only if your manual launch needs them (see below).
3. Choose your model library folder, then open the **Profile** tab and pick a model in the GUI Builder, or point the profile at an existing native JSON config. The picker in the top bar switches between saved profiles.
4. Press **Start**, wait for **Ready**, and copy the API URL and key from the Connection card.
5. Press **Stop** when finished, particularly before gaming. An unloaded model can be loaded again by the next request; a stopped server cannot.

Changes made while Basalt runs apply after a restart; the button then reads **Restart to Apply**. Closing the window keeps Caldera in the notification area. **Stop Basalt and Exit** there ends both Basalt and Caldera. To update, exit Caldera and run the new installer, or replace the portable folder; your profiles and settings are kept. The installed version is shown at the bottom of Settings.

### Verified Basalt setup

This manual launch works with the v0.7.3 Windows x64 release and is what Caldera reproduces. Python packages were installed into the release's own `.venv`, which Basalt finds by itself.

```powershell
cd <release-root>
$env:PATH = "<release-root>\.venv\Lib\site-packages\nvidia\cu13\bin\x86_64;$env:PATH"
.\bin\basalt.exe serve --config <config.json> --host 0.0.0.0 --port 8080 --api-key-file <key-file>
```

The `PATH` line is needed when the CUDA 13 runtime comes from the Python packages rather than a system installation. Without it, `basalt.exe` exits at once with code `-1073741515` (0xC0000135) and prints nothing. In Caldera, put that folder in **Settings → Additional PATH**; leave it blank if your system already provides CUDA.

The local endpoint defaults to `http://127.0.0.1:8080/v1` for OpenAI-compatible clients. LAN clients use the PC's actual LAN IPv4 address and the same port. The engine's browser console uses the same listener.

Caldera stores its preferences under `%LOCALAPPDATA%\Caldera`. The portable ZIP and the installer use the same app data; nothing is saved in the extracted folder. Engine and model files stay where the user put them. If `settings.json` or `profiles.json` is damaged, Caldera says so, starts with defaults and keeps the old file beside it as `.damaged`.

### Building

```powershell
dotnet build Caldera.slnx
dotnet test Caldera.slnx
.\packaging\build.ps1        # self-contained folder, portable ZIP and (with Inno Setup 6) installer in .\artifacts
```

For development, `Caldera.exe --data-dir <folder>` keeps test settings apart from your own, and `--mock-engine` starts Basalt's mock engine, which uses no GPU memory. With a user-local SDK, set `DOTNET_ROOT` before running the debug build.

Contributors and coding agents should read [SPEC.md](SPEC.md), [AGENTS.md](AGENTS.md) and [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md), which records what was tested and what was not.

## Security and limitations

Caldera targets a trusted home network. Basalt binds to `0.0.0.0` with an editable, persistent API key. Native HTTP is not encrypted, and authenticated LAN clients may also access native management and monitoring functions. Some upstream routes may be public. Windows firewall configuration is the user's responsibility; do not expose the listener to the internet.

Neither Caldera nor Basalt starts automatically by default. Caldera stops only its own tracked process tree; rare cleanup failures may require manual intervention. Model-specific metrics and API options depend on the installed Basalt release. Caldera is not a hardened service, resource manager or compatibility layer.

## Roadmap

Phases 1 to 3 are implemented, apart from the open checks listed in the implementation plan. Version 1.1 refined the interface without adding scope. Version 1.2 made it faster and lighter, and fixed several bugs. Version 1.2.1 added a check for new Basalt releases and one-click profiles from the Models tab. Version 1.2.2 fixes problems found in a code review.

| Phase | Focus |
| --- | --- |
| 1 | Prove a working native Basalt launch on Windows and confirm essential APIs. |
| 2 | Implement the core desktop launcher, profiles, process control and direct API access. |
| 3 | Complete monitoring and practical conveniences; validate and package v1.0. |
| Post-launch | Consider managed engine installation, uv dependency provisioning, user-triggered updates, repair and relocation. |

No engine installer or updater scaffolding is part of v1.0. See the [implementation plan](IMPLEMENTATION_PLAN.md) for the build sequence and the [specification](SPEC.md#10-post-launch-roadmap-not-v10-requirements) for later scope.

## Documentation

| File | Purpose |
| --- | --- |
| [SPEC.md](SPEC.md) | Product requirements, defaults, boundaries and native Basalt reference. |
| [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md) | Lightweight development and testing sequence. |
| [AGENTS.md](AGENTS.md) | Shared instructions for coding agents. |
| [CLAUDE.md](CLAUDE.md) | Claude Code entry point to shared instructions. |

## License and acknowledgments

Caldera is licensed under [GPL-3.0](LICENSE). It is an independent, unofficial project, not affiliated with Basalt.

The [Basalt project](https://github.com/jesdga95/basalt) provides the inference engine and native interfaces. The [Strata & Basalt Inference Manager](https://github.com/Scroungey21/strata-basalt-inference-manager) is a reference for native telemetry interpretation and Windows launch behavior. Other interface inspiration includes [Clochan](https://github.com/mikedeblin/Clochan), [Plinth](https://github.com/Scorp1o117/plinth), [Strata](https://github.com/Niko1221/Strata) and [Basalt Win+GUI](https://github.com/mkajnar/basalt_win-GUI).

No code from these projects is included; see [third-party notices](THIRD-PARTY-NOTICES.md) for what packaged builds contain. Any code reused later must retain its notices. Basalt and its runtime dependencies are separately installed and are not included in the v1.0 Caldera distribution.
