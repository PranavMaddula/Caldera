# Contributing

Bug reports, fixes and small improvements are welcome. For anything larger, please open an issue first so we can agree on the approach.

## Reporting a bug

Please include:

- your Caldera version (shown at the bottom of **Settings**), Basalt version and GPU
- what you did, what you expected and what happened
- the relevant lines from the **Logs** tab, and `%LOCALAPPDATA%\Caldera\error.txt` if it exists

Logs can contain file paths and other private details. Check them before posting, and never post your API key.

## Building and testing

You need Windows 11 x64 and the .NET 10 SDK.

```powershell
dotnet build Caldera.slnx
dotnet test Caldera.slnx
```

Two options help during development:

| Option | Effect |
| --- | --- |
| `--data-dir <folder>` | Uses a separate folder for settings and profiles, so your own are left alone. |
| `--mock-engine` | Starts Basalt's mock engine, which needs no GPU memory. It still needs a Basalt installation. |

```powershell
dotnet run --project src\Caldera -- --data-dir C:\Temp\caldera-dev --mock-engine
```

Only one copy of Caldera can run at a time, so exit the installed one first.

## Guidelines

- **Keep it small.** Caldera is one WinForms app with no runtime dependencies beyond .NET. Basalt owns inference, model loading and configuration checks; Caldera should not duplicate them.
- **Leave the user's files alone.** Never change the Basalt installation, models or imported configs.
- **Stop only what Caldera started.** Never end processes by name.
- **Check the interface** in light and dark themes and at the minimum window size. Names use Title Case; explanations use sentence case.
- **Add a test** for logic that can be tested without a GPU.

By contributing, you agree that your work is licensed under [GPL-3.0](LICENSE).
