# Caldera

**Lightweight desktop control for Basalt.**

A small native Windows desktop application for launching, configuring and monitoring an existing [Basalt](https://github.com/jesdga95/basalt) inference installation. Save repeatable model profiles, see what the engine is doing and serve local or homelab clients directly through Basalt's native API.

**Caldera is the control panel. Basalt is the inference engine. Clients connect directly to Basalt.**

> [!NOTE]
> **Status: pre-implementation.** The v1.0 design is defined in [SPEC.md](SPEC.md). No application binaries, tested builds or release downloads exist yet. The first release focuses on operation of an existing Basalt installation; managed installation and updates are later work.

[Why](#why-this-project) · [Capabilities](#capabilities) · [Architecture](#architecture) · [Getting started](#getting-started) · [Security and limitations](#security-and-limitations) · [Roadmap](#roadmap) · [Documentation](#documentation)

## Why this project?

Basalt already provides an inference engine, native API, model lifecycle controls and a capable web console. Caldera makes common operations more convenient without replacing any of those systems.

It is intended for a personal Windows gaming PC or homelab inference node: start a model when needed, inspect performance, copy connection details for clients such as Rakazo or Bifrost, and stop the engine before gaming. No extra service, proxy, model downloader or browser runtime is required.

## Capabilities

The following describes the **planned v1.0**, not implemented features.

| Capability | Planned behavior |
| --- | --- |
| Existing Basalt installation | Select an existing executable; optionally specify its working directory, Python executable and child PATH overrides. |
| Local model library | Refresh and sort local `.basalt` files without moving or modifying them. |
| Launch profiles | GUI-generated native JSON or an existing JSON file; named profiles, favorites, notes and optional native usage persistence. |
| Model and server controls | Start, stop, restart, native load/unload, optional lazy loading and idle unloading. |
| Direct API | One native LAN listener, configurable port, persistent API key, copyable connection information and client examples. |
| Live dashboard | Engine state, resource usage, request activity, throughput and rolling 60-second sparklines from available native metrics. |
| Diagnostics | In-memory engine output, manual log export, native errors and shortcuts to Basalt's console and request monitor. |
| Test Chat | Small temporary plain-text conversation for checking inference; optional native token counting and response statistics. |
| Desktop integration | Tray controls, favorite launches, optional compact monitor, native themes and opt-in startup/prevent-sleep settings. |
| Distribution | Self-contained Windows x64 ZIP and per-user installer, containing Caldera only. |

Optional conveniences are best-effort. Where Basalt does not expose a capability, Caldera may show N/A or delegate to the native console rather than implement another subsystem.

## Architecture

One C# WinForms process starts a user-selected Basalt executable and reads its native APIs. Profiles and preferences live in local JSON; short telemetry histories and logs remain in memory. Caldera neither serves inference nor forwards external requests.

```mermaid
flowchart TB
    OWNER["Desktop user"] --> UI
    subgraph PC["Windows 11 PC"]
        subgraph CALDERA["Caldera · WinForms"]
            UI["Dashboard · profiles · tray · test chat"]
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
- For development: the .NET 10 SDK. Inno Setup is required only for building the Caldera installer.

### Planned first-run workflow

1. Extract the Caldera ZIP into a dedicated application folder or run the Caldera installer once available.
2. Select the existing Basalt executable and any launch-environment overrides needed to reproduce a working manual launch.
3. Select a model library and create a GUI profile or reference an existing native JSON configuration.
4. Start Basalt, watch its loading state and copy the API URL and key when needed.
5. Stop Basalt when finished, particularly before gaming. Idle unloading alone is not a guarantee that a later request will not reload the model.

The local endpoint defaults to `http://127.0.0.1:8080/v1` for OpenAI-compatible clients. LAN clients use the PC's actual LAN IPv4 address and the same port. The engine's browser console uses the same listener.

Caldera stores its preferences under `%LOCALAPPDATA%\Caldera`. ZIP and installer use the same app data. Engine and model files stay where the user put them.

### Development

Open the repository root in Claude Code or another coding agent on the Windows PC. Read [SPEC.md](SPEC.md), [AGENTS.md](AGENTS.md) and [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md). Start with the native launch spike and then build the operational application. The source tree, build commands and verified manual Basalt setup will be documented as implementation proceeds; there are no buildable projects yet.

## Security and limitations

Caldera targets a trusted home network. Basalt binds to `0.0.0.0` with an editable, persistent API key. Native HTTP is not encrypted, and authenticated LAN clients may also access native management and monitoring functions. Some upstream routes may be public. Windows firewall configuration is the user's responsibility; do not expose the listener to the internet.

Neither Caldera nor Basalt starts automatically by default. Caldera stops only its own tracked process tree; rare cleanup failures may require manual intervention. Model-specific metrics and API options depend on the installed Basalt release. Caldera is not a hardened service, resource manager or compatibility layer.

## Roadmap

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

Any reused code must retain its applicable notices and be attributed when incorporated. Basalt and its runtime dependencies are separately installed and are not included in the v1.0 Caldera distribution.
