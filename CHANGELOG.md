# Changelog

Downloads and checksums for each version are on the [Releases](https://github.com/PranavMaddula/Caldera/releases) page.

## [1.3.0] - 2026-12-16

### Added

- KV Cache lists only the types the selected model takes, once Basalt 0.8.0 or newer has run it.
- **Default** names what it stands for, such as **Default (High)** for reasoning or **Default (fp16)** for the KV cache, when Basalt reports it.
- Drafter offers `dmtp`, and KV Cache offers `f32`.

### Changed

- Tested with Basalt 0.8.0. Help for a missing cuBLAS covers it: Basalt no longer needs the CUDA runtime library (cudart).

### Removed

- KV Cache no longer offers `q4_0`, which Basalt 0.8.0 removed. A saved profile keeps it, marked as removed; use `nvfp4` instead.

## [1.2.3] - 2026-12-15

The app works the same as 1.2.2.

### Changed

- The downloads include the new README, with screenshots, client setup and troubleshooting.

## [1.2.2] - 2026-12-15

### Added

- The notification area menu names the profile it will start.
- Esc stops a reply from anywhere on the Chat page.

### Fixed

- If Basalt crashed and was started again straight away, Caldera could stop the new process.
- `NaN`, `Infinity` and numbers that are too large are refused in Temperature and Resident Budget. In Chat they left the button stuck on **Stop**.
- Chat sends a reasoning level only when the running model offers levels, and a failed check no longer replaces the saved levels.
- Logs show the exit code and **Copy Last Error** after every unexpected exit.
- Settings accept only absolute paths for the working directory and Python, and an import without a usable profile is refused.
- Copied examples work with quotes in a custom API key.
- Basalt can no longer be started from the notification area while Settings or a question is open.

## [1.2.1] - 2026-12-15

### Added

- **New Profile** on the Models tab creates a profile with default settings for the selected model.
- **Basalt Updates** in Settings checks GitHub for a newer Basalt release, on request or (if turned on) when Caldera opens. Nothing is downloaded or installed.

### Fixed

- After loading or unloading a model, the profile picker could take the keyboard, so an arrow key would switch profiles.
- After **Use in Profile**, the button kept the keyboard although its page was no longer showing.

## [1.2] - 2026-12-15

### Changed

- Opens in about 0.4 s instead of 0.9 s, and uses about 19 MB of private memory in the notification area instead of 54 MB (measured on one PC).
- Copied API keys stay out of Windows clipboard history and cloud sync.
- A config path that is not a `.json` file opens in Notepad and is never run.
- Names in the interface use Title Case.

### Fixed

- Saving while switching profiles could leave the picker on one profile while **Start** used another.
- **Stop** during a manual model load opened an error window.
- With the CUDA folder missing, Caldera stayed at "Starting". It now says what is wrong at once.
- A damaged profiles file was replaced by defaults without a copy. The old file is now kept as `.damaged`.
- A maximized window came back at normal size after being minimized.
- Several timing problems when Basalt starts, stops or exits at the same moment.

## [1.1] - 2026-12-14

### Added

- Engine status in a box colored by state, with a progress line while a model loads.
- Overview shows what **Start** would launch while Basalt is stopped, and guides a new setup one step at a time.
- Chat shortcuts: Enter sends, Shift+Enter adds a line, Esc stops.
- **Discard** for profile edits, and Ctrl+S to save them.
- Settings shows Caldera's version.

### Changed

- Menus and messages follow the light or dark theme.
- Opening Caldera a second time shows the window that is already running.
- Faster startup and lower memory use.

### Fixed

- Unsaved profile edits could be lost when a value was invalid or when exiting.
- **Restart** stopped Basalt even when the new settings were invalid.
- A new or "Save as" profile was not selected the next time Caldera opened.
- Scrolling a page could change a drop-down under the pointer.
- Some sizes did not follow display scaling.

## [1.0] - 2026-12-14

First release: launch profiles, start and stop, live metrics, chat, logs, notification area controls, a compact monitor, and installer and portable packages.

[1.3.0]: https://github.com/PranavMaddula/Caldera/compare/v1.2.3...v1.3.0
[1.2.3]: https://github.com/PranavMaddula/Caldera/compare/v1.2.2...v1.2.3
[1.2.2]: https://github.com/PranavMaddula/Caldera/compare/v1.2.1...v1.2.2
[1.2.1]: https://github.com/PranavMaddula/Caldera/compare/v1.2...v1.2.1
[1.2]: https://github.com/PranavMaddula/Caldera/compare/v1.1...v1.2
[1.1]: https://github.com/PranavMaddula/Caldera/compare/v1.0...v1.1
[1.0]: https://github.com/PranavMaddula/Caldera/releases/tag/v1.0
