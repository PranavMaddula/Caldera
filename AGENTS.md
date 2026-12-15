# Caldera — agent instructions

**Lightweight desktop control for Basalt.**

## Read first

- [SPEC.md](SPEC.md) is the authoritative v1.0 product specification. Read it before changing behavior.
- [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md) defines the build order. Resume at the first incomplete phase; keep the checklist accurate.
- [README.md](README.md) is user-facing documentation. Do not advertise functionality until it exists and has been exercised.
- If a document conflicts with the spec, follow the spec and correct the secondary document. Explicit owner instructions supersede prior decisions. Ask only when a material product decision cannot be resolved from these sources.

## Engineering rules

- This is a personal homelab tool for Windows 11 x64, not enterprise software. Prefer the smallest maintainable implementation over hypothetical future robustness.
- Use C#, WinForms, .NET 10 LTS, standard .NET APIs and minimal Windows interop. One application, one managed Basalt server. No generic engine adapter, DI framework, web runtime, proxy, database, background service or separate collector.
- Basalt owns inference, native configuration validation, loading, idle unloading and API serving. Use the actual installed stable release's tagged docs and source; never assume upstream `main` features are released.
- Operate an existing working Basalt installation only. No installation, provisioning, update checks, dependency repair, cache cleanup, relocation or future installer abstractions in v1.0. Do not modify the engine, dependencies, models or imported configs. The app's own ZIP and installer are in scope.
- Treat UI quality as a core requirement (SPEC.md §2). Design a clean, modern, cohesive native Windows interface around the primary workflows; use consistent spacing, hierarchy and accessible controls. Keep advanced options out of the main path, inspect the actual running UI during development, and fix obvious usability issues. Do not introduce a UI framework or styling subsystem.
- Keep GUI Builder and JSON File modes separate. Use native config and CLI overrides specified in SPEC.md. Surface upstream errors rather than duplicate validation. Track selected editor vs. active launch correctly.
- Use ordinary .NET process-tree termination for the tracked process only. No custom Job Objects, crash reconciliation or orphan scanner. Manual recovery is acceptable in rare failure cases.
- Reuse one async native metrics polling loop and simple in-memory histories/logs. No independent telemetry pipeline, persistence, usage accounting, reconstructed timings or custom hardware collectors. Use N/A when a field is unavailable.
- Optional conveniences should be omitted if they require disproportionate work or dependencies. Do not remove a core capability or change a user-approved default without raising the issue.
- Prefer upstream code/techniques for native contracts; inspect references in SPEC.md §§7 and 9. Port only useful pieces; preserve licenses and attribution. Do not copy unrelated systems.

## Work and test on Windows

- Inspect the actual repository and machine before choosing commands or paths. Use the .NET CLI and short PowerShell checks; build and run the relevant tests after changes. Avoid a custom test harness, formal qualification process or mandatory external review cycle.
- Establish the real Basalt executable, working directory, model, release and launch environment in the technical spike. Do not embed the owner's paths or API key in source or test fixtures.
- The owner uses this as a primary gaming PC. Confirm availability before GPU inference; coordinate a live test window, use an existing selected model, short requests and a free test port, and clean up only test-owned processes. Within an agreed window, execute normal tests autonomously rather than hand the owner a checklist.
- Do not overwrite existing installations or user files, download models, change system PATH, firewall, drivers, power plans or other system settings, or perform elevated installation without owner authorization. Native opt-in application settings are governed by SPEC.md.
- Keep keys, private configs, actual prompts and logs out of Git. Use disposable test paths, throwaway keys and non-sensitive sample prompts; avoid printing secrets in reports. Never kill processes by executable name.
- Use real Windows validation for launch, authenticated inference and normal shutdown. Native mock-engine mode is optional for additional cheap checks; it does not replace a real run. Verify LAN from another device if accessible; report any missing checks instead of claiming success.

## Finish a change

Keep changes focused. Do not invent files, commands, passing tests or implemented features. Record what actually worked, what failed, what remains and why an optional feature was omitted. Update the plan and README only as needed. Use ordinary local commits if requested; do not push, publish a release or alter remote settings without authorization.
