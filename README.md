<h1 align="center">
  <img src="docs/images/icon.png" width="72" alt=""><br>
  Caldera
</h1>

<p align="center">A lightweight Windows desktop app for running and monitoring <a href="https://github.com/jesdga95/basalt">Basalt</a>.</p>

<p align="center">
  <a href="https://github.com/PranavMaddula/Caldera/releases/latest"><img src="https://img.shields.io/github/v/release/PranavMaddula/Caldera" alt="Latest release"></a>
  <a href="https://github.com/PranavMaddula/Caldera/actions/workflows/build.yml"><img src="https://github.com/PranavMaddula/Caldera/actions/workflows/build.yml/badge.svg" alt="Build status"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/PranavMaddula/Caldera" alt="License: GPL-3.0"></a>
</p>

<p align="center">
  <a href="#installation">Installation</a> ·
  <a href="#quick-start">Quick start</a> ·
  <a href="#connecting-clients">Connecting clients</a> ·
  <a href="#troubleshooting">Troubleshooting</a> ·
  <a href="CHANGELOG.md">Changelog</a>
</p>

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/images/overview-light.png">
  <img src="docs/images/overview-dark.png" alt="Caldera's Overview tab while a model answers: connection details, activity, and graphs for GPU, VRAM, CPU, RAM and speed">
</picture>

Basalt is a local inference engine with its own API and web console. Caldera adds a native desktop front end: save a launch profile for each model, start and stop the engine with one click, see what it is doing, and free the GPU when you want it back.

Clients connect directly to Basalt, so Caldera adds no proxy, background service or extra runtime.

## Features

- **Launch profiles:** build a configuration in the app, or use an existing Basalt JSON file as it is. Mark favorites and start them from the notification area.
- **Engine control:** start, stop and restart Basalt, load and unload the model, load on the first request, or unload after idle time.
- **Live metrics:** GPU, VRAM, CPU, RAM and speed graphs for the last 60 seconds, plus recent requests, hardware details and active engine settings.
- **Ready-to-copy connection details:** local and network URLs, the API key, and cURL, PowerShell, OpenAI and Anthropic examples.
- **Built-in chat:** try a model with streamed replies, separate reasoning, token counts and response speed.
- **Model library:** browse your local `.basalt` files and create a profile from one.
- **Desktop extras:** an always-on-top compact monitor, light and dark themes, and optional settings to start with Windows or keep the PC awake.
- **Light on resources:** opens in about half a second and uses about 20 MB of private memory in the notification area (measured on one PC).

| Chat | Metrics | Profile |
| --- | --- | --- |
| [![Chat tab with a streamed answer and its reasoning](docs/images/chat.png)](docs/images/chat.png) | [![Metrics tab with recent requests, performance and hardware](docs/images/metrics.png)](docs/images/metrics.png) | [![Profile tab with model, memory and advanced settings](docs/images/profile.png)](docs/images/profile.png) |

## Requirements

- Windows 11 x64
- An NVIDIA GPU supported by Basalt
- A working [Basalt for Windows](https://github.com/jesdga95/basalt/releases/latest) installation. Caldera is tested with v0.8.0 and v0.7.3.
- At least one `.basalt` model

Caldera does not install Basalt or download models. You don't need to install .NET.

## Installation

Download one of these from the [latest release](https://github.com/PranavMaddula/Caldera/releases/latest):

| File | What it does |
| --- | --- |
| `Caldera-<version>-win-x64-setup.exe` | Installs for your user only, with a Start menu entry. No administrator rights needed. |
| `Caldera-<version>-win-x64-portable.zip` | Needs no installation. Extract it and open `Caldera.exe`. |

The files are not code-signed, so Windows SmartScreen may warn when you open them. Each release lists SHA-256 checksums you can compare.

**To update**, exit Caldera from its notification area icon, then run the new installer or replace the portable folder. Your profiles and settings are kept.

## Quick start

1. Open Caldera and choose `bin\basalt.exe` in your Basalt folder.
2. Choose the folder that holds your models.
3. On the **Profile** tab, pick a model and save the profile. The default settings are a good start.
4. Press **Start** and wait for **Ready**.
5. Try it on the **Chat** tab, or copy the connection details from **Overview** into your client.

Press **Stop** to end Basalt and free the GPU. **Unload Model** also frees GPU memory but keeps the server running, so the next request loads the model again.

Closing the window keeps Caldera in the notification area. To quit, choose **Stop Basalt and Exit** there.

## Connecting clients

Basalt serves OpenAI-compatible and Anthropic-compatible APIs. With the default port:

| Setting | Value |
| --- | --- |
| OpenAI base URL | `http://127.0.0.1:8080/v1` |
| Anthropic base URL | `http://127.0.0.1:8080` |
| API key | Created on first use. Copy it from **Overview**, or change it in **Settings**. |

From another device on your network, use the LAN address shown on **Overview** instead of `127.0.0.1`. You may need to allow Basalt through Windows Firewall.

```powershell
curl.exe http://127.0.0.1:8080/v1/models -H "Authorization: Bearer <api-key>"
```

## Security

Basalt listens on all network interfaces and requires the API key, although some pages, such as its health check, are public. Traffic is unencrypted HTTP, and anyone with the key can also load and unload models. Use it only on a network you trust, and don't expose the port to the internet.

Caldera sends no telemetry. It contacts GitHub only to check for a new Basalt release, when you ask or if you turn on the check at startup.

## Your data

Settings, profiles and the API key are stored in `%LOCALAPPDATA%\Caldera`, for both the installer and the portable version. Uninstalling leaves this folder in place. Caldera keeps chats and logs in memory unless you save them; Basalt also writes its own engine log.

Caldera never changes your Basalt installation, your models or the JSON files you point it at.

## Troubleshooting

**"cuBLAS 13 did not load", or Basalt exits at once with `0xC0000135`.** Basalt needs `cublas64_13.dll` and `cublasLt64_13.dll` from CUDA 13, beside `basalt.exe` or in a folder on PATH. Versions up to 0.7.3 also need `cudart64_13.dll`. If the files are in another folder, add it under **Settings → Additional PATH**. For example, CUDA installed through the Python packages of Basalt 0.7.3 is in:

```text
<basalt-folder>\.venv\Lib\site-packages\nvidia\cu13\bin\x86_64
```

**The port is already in use.** Another program, or a Basalt you started yourself, is using it. Close that program or change the port in **Settings**.

**A large model doesn't load.** Models bigger than your VRAM also need system memory and page file space. The **Logs** tab shows Basalt's own message.

**GPU memory is still in use after a crash.** Caldera stops the Basalt processes it started, but a child process can outlive a crash. End it in Task Manager.

For anything else, check the **Logs** tab and [open an issue](https://github.com/PranavMaddula/Caldera/issues).

## Known limitations

- Caldera runs one Basalt server at a time and doesn't attach to one you started yourself.
- Profiles built in the app use one model and one GPU. Use a JSON file for anything else.
- If a JSON file sets `web-port` (new in Basalt 0.8.0), **Open Basalt Console** and **Load/Unload Model** do not work, because Basalt moves them to that port.
- Access from another device and display scaling above 100% have had little testing. Reports are welcome.

## Building from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), and [Inno Setup 6](https://jrsoftware.org/isinfo.php) if you want the installer.

```powershell
git clone https://github.com/PranavMaddula/Caldera.git
cd Caldera
dotnet test Caldera.slnx
.\packaging\build.ps1
```

The packages are written to `artifacts`. See [CONTRIBUTING.md](CONTRIBUTING.md) for development options and guidelines.

## Acknowledgments

Caldera is an independent project and is not affiliated with Basalt. Thanks to:

- [Basalt](https://github.com/jesdga95/basalt), the inference engine it runs
- [Strata & Basalt Inference Manager](https://github.com/Scroungey21/strata-basalt-inference-manager), a reference for reading Basalt's metrics and launching it on Windows
- [Clochan](https://github.com/mikedeblin/Clochan), [Plinth](https://github.com/Scorp1o117/plinth), [Strata](https://github.com/Niko1221/Strata) and [Basalt Win+GUI](https://github.com/mkajnar/basalt_win-GUI), for interface ideas

## License

[GPL-3.0](LICENSE). Packaged builds also include the .NET runtime; see [third-party notices](THIRD-PARTY-NOTICES.md).
