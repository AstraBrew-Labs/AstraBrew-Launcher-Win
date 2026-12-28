# ![AstraBrew Launcher](docs/images/launcher-banner.png)

<p align="center">
  <a href="README.md" lang="zh-CN">简体中文</a> · <strong>English</strong>
</p>
<p align="center">
  <a href="https://github.com/AstraBrew-Labs/AstraBrew-Launcher-Win/releases"><strong>Download from GitHub</strong></a> ·
  <a href="https://gitcode.com/AstraBrew-Labs/AstraBrew-Launcher-Win/releases"><strong>Download from GitCode</strong></a> ·
  <a href="https://launcher.astrabrew.cn/en/guide">Documentation</a> ·
  <a href="CHANGELOG.md">Changelog (Chinese)</a> ·
  <a href="https://github.com/AstraBrew-Labs/AstraBrew-Launcher-Win/issues">Report an issue</a>
</p>

## Overview

**AstraBrew Launcher** is a Windows desktop app for installing, running, and managing [SillyTavern](https://github.com/SillyTavern/SillyTavern) (ST) and [TauriTavern](https://github.com/Darkatse/TauriTavern) (TT). Install either one or both. You can switch between them and pick up the same chat with the same character, while keeping your interface preferences and API keys separate.

- **Versions:** Install a built-in tavern, add an existing ST installation, switch versions, and check the runtime requirements for each engine.
- **Resources and workbenches:** Browse chats and import, preview, or edit character cards, lorebooks, and presets.
- **Extensions:** Copy, move, or share third-party front-end extensions between ST and TT. Choose where each extension is enabled.
- **Process management:** Start, restart, or stop a tavern from the dashboard. Check the console and logs for progress and errors.

This README covers the `v2` branch. For features available in a particular download, check its release notes.

[Quick start](#quick-start) · [Usage](#usage) · [Troubleshooting](#troubleshooting) · [Development and builds](#development-and-builds) · [Contributing](#contributing) · [License](#license) · [Acknowledgments](#acknowledgments)

## Quick start

### 1. Download the launcher

Choose a file that matches your Windows architecture from [GitHub Releases](https://github.com/AstraBrew-Labs/AstraBrew-Launcher-Win/releases) or [GitCode Releases](https://gitcode.com/AstraBrew-Labs/AstraBrew-Launcher-Win/releases). You only need one of these packages:

| File | How to use it |
| --- | --- |
| `*-setup.exe` | Recommended for most users. Run the installer and follow the prompts. |
| `*.zip` | Portable. Extract the entire archive, then run `AstraBrew Launcher.exe`. The EXE alone is not enough. |
| `*.msi` | Choose this package if you need to use Windows Installer directly. |

The `Source code` archives are not runnable packages. To compile the launcher yourself, see [Development and builds](#development-and-builds).

### 2. Choose a tavern

| What do you want to do? | Choose | Requirements |
| --- | --- | --- |
| Use a native desktop window with minimal setup | **TT stable**, or Canary to try upcoming changes | The portable build needs WebView2. No ST, Node.js, Git, or PM2 required. |
| Use a browser, an embedded desktop window, or server mode | **Built-in ST** or an existing local installation | Node.js and npm. Installing and updating built-in ST also requires Git. Desktop mode needs WebView2. |
| Run or debug TT from source | **TT Development** | WebView2, Git, Node.js 22.13+, pnpm 11, stable Rust with Cargo, and the MSVC C++ toolchain. |

**TT currently supports native desktop mode only.** For a TT-only setup, select the stable TT build during onboarding. You do not need to install ST first.

### 3. Finish setup and launch

1. Choose whether to import existing data, then follow the network and runtime checks. If you already have ST, add its folder as a local instance.
2. Install your chosen tavern. Select **Shared** to use the same resources in both engines, or **Per instance** for separate libraries.
3. On the **Dashboard**, check the current instance and select **Start**. The launcher tour appears automatically after you finish setup for the first time.

To replay the tour without reinstalling anything, go to **Settings → Advanced → Developer → Launcher tour → Replay tour**.

## Usage

### Switch taverns and versions

Stop the current tavern first. Open **Versions → Built-in versions**, select ST or TT on the same card, and use **Switch version** to install a build. Select **Set as current** for ST or **Use this version** for TT. Manage existing ST folders under **Versions → Local**.

- **TT Development** checks out the `dev` branch, runs `pnpm install` during installation, and starts with `pnpm run tauri:dev`. The first build can take a while. Follow its progress in **Console**.
- **To update the launcher itself**, go to **About → Check for updates**. This does not switch tavern versions.

### Share or separate your resources

Stop the tavern before changing **Data location** in Settings. Switching modes changes the active folder without merging your libraries.

| Mode | What happens to your files |
| --- | --- |
| Shared | `data\shared` holds character cards, chats, lorebooks, presets, backgrounds, and user extensions. Each engine keeps its own interface settings, connection details, API keys, and extension toggles. |
| Per instance | ST uses the selected instance's data folder. TT uses `data\tauritavern\isolated`. Both resources and settings stay separate. |

> **Shared resources are a single set of files.** Editing or deleting one affects every instance that uses it. The launcher backs up existing resources when it first prepares the shared library. Keep regular backups of important data as well.

Select a character card, lorebook, or preset in **Resources**, then choose **Open workbench** to edit it. If something appears to be missing after a switch, check the current instance and data mode first.

### Import data or move the data folder

| Goal | Steps |
| --- | --- |
| Import a standalone TT profile | Exit TT from the system tray. In **Import data** during setup, confirm the import from `%APPDATA%\com.tauritavern.client\data`. The launcher copies the profile to TT's **Per instance** folder and leaves the original intact. If the destination already contains data, the launcher backs it up and replaces it rather than merging the two profiles. |
| Move launcher data to another drive | Stop the tavern. In **Settings → Advanced**, search for **Default data folder** and select a new folder. The launcher exits, a separate window shows migration progress, and the launcher reopens when the move finishes. |

The default data root is `%APPDATA%\AstraBrew Launcher`, separate from the installation folder. Imported profiles may contain API keys. Keep your backups private.

### Use extensions across ST and TT

Start each tavern once and exit both. In **Extensions**, select **ST ↔ TT** next to a third-party front-end extension. For a global ST extension, you can also select **Move to TT**.

| Action | Result |
| --- | --- |
| Copy | Keep the original. Update or delete each copy independently. |
| Move | Transfer the files to the other engine and remove the original. Tavern settings stay where they are. |
| Share | Once both engines have started in **Shared** mode, move the extension into the shared user library. Updates and deletions affect every instance using that copy. |

Under **Enable in**, check ST, TT, both, or neither. Checking an engine that lacks the extension copies it there automatically. If both engines have an extension with the same folder name, only the toggles change. Files are not overwritten. **To disable an extension, uncheck it instead of deleting it.** Compatibility depends on the extension and the target engine.

## Troubleshooting

**Downloads are slow or failing.** Check GitHub connectivity and the download channel in Settings. TT can try GitCode first and fall back to GitHub if the mirror lacks a build or its source branch is behind.

**TT is not using the launcher proxy.** In **Settings → Advanced → Network**, choose **Custom** or **System proxy**, then restart TT from the launcher. TT needs a fixed address. If Windows uses PAC or auto-detection, enter a custom address instead. TT stores the address and any embedded credentials in the current local profile. Turning off the proxy and restarting TT clears the address previously synced by the launcher.

**TT is still running after I close its window.** Check the system tray and Dashboard. Try a normal stop first. Force a shutdown only if TT is unresponsive, as you may lose unsaved work.

## Development and builds

These instructions build **AstraBrew Launcher**, not the TT development build. On Windows, install Git, the .NET 8 SDK, the Windows SDK, and the WinUI 3 development tools. The examples below use PowerShell and x64.

### Clone and build

```powershell
git clone --branch v2 https://github.com/AstraBrew-Labs/AstraBrew-Launcher-Win.git
cd AstraBrew-Launcher-Win
dotnet build "AstraBrew Launcher.csproj" -c Debug -p:Platform=x64
```

You can also clone the `v2` branch from [GitCode](https://gitcode.com/AstraBrew-Labs/AstraBrew-Launcher-Win). After the build succeeds, run `bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\AstraBrew Launcher.exe`.

| Configuration | Purpose |
| --- | --- |
| `Debug` | Local development and debugging |
| `Alpha` | Previewing new features |
| `Beta` | Pre-release testing |
| `Release` | Production builds. The raw build depends on installed runtimes. Use the packaging script for distribution. |

### Run tests and localization checks

```powershell
dotnet run --project tests/Launcher.Tests.csproj
powershell -NoProfile -ExecutionPolicy Bypass -File tools\check-strings.ps1
```

### Create distribution packages

Exit the launcher and updater first. The following command clears `dist\Beta\build\` before generating a portable ZIP, an MSI, a setup executable, checksums, and build metadata.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\package.ps1 -Configuration Beta -Platform x64
```

## Contributing

Bug reports, translations, documentation improvements, and code contributions are welcome. Start with the [project guidelines](AGENTS.md) (in Chinese).

- **Report an issue:** Search [existing issues](https://github.com/AstraBrew-Labs/AstraBrew-Launcher-Win/issues) first. Include your Windows version, launcher version and channel, tavern engine and version, data mode, steps to reproduce, and expected versus actual behavior. Redact API keys, proxy credentials, and private chats from screenshots and logs.
- **Make a change:** Fork the repository and branch from `v2`. Keep each change focused. Update both [Chinese](Strings/zh-CN/Resources.resw) and [English](Strings/en-US/Resources.resw) resources for UI text changes. Document user-visible changes under `未发布` (Unreleased) in the [changelog](CHANGELOG.md). Leave version numbers unchanged.
- **Open a pull request:** Run the build and checks above, then target `v2`. Explain why the change is needed and how you verified it. Include screenshots for UI changes and use temporary folders to test migrations.

## License

AstraBrew Launcher is licensed under the [Apache License 2.0](LICENSE.txt). SillyTavern, TauriTavern, third-party extensions, fonts, and other dependencies are subject to their own licenses.

## Acknowledgments

Thank you to the developers and communities of [SillyTavern](https://github.com/SillyTavern/SillyTavern) and [TauriTavern](https://github.com/Darkatse/TauriTavern). The launcher is built with .NET, WinUI 3, and the Windows App SDK. It uses WebView2 for the embedded desktop window and QRCoder for device access QR codes.

We also thank everyone who shares reproduction steps, tests on different Windows setups, improves translations, or contributes code.
