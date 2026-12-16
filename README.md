# AnyHDR

<img src="src/LumaForge.App/Brand/AnyHDR.svg" width="96" alt="AnyHDR spectrum logo">

**Any game. A new dynamic range.**  
Created by Tanmay Mathur · Windows x64 · GPL-3.0-only

[Download AnyHDR](https://github.com/Tanmaym0607/AnyHDR/releases/latest) · [Browser setup](BROWSER_SETUP.md) · [Release notes](CHANGELOG.md)

Convert indie and AAA games from SDR to HDR, or improve the look of existing HDR with AnyHDR.

AnyHDR manages Windows HDR and processes a selected game window in real time. It uses Windows Graphics Capture, Direct3D 11 and a linear-light shader. The game keeps its own window and input. External capture works without game modifications. The optional [Cyberpunk 2077 add-on](docs/CYBERPUNK.md) applies HDR inside the game through ReShade.

## New in 1.1

Choose **Reference HDR** for an SDR-like look with brighter small reflections. In **Profiles**, select **Use Advanced HDR when available** to prefer a supported game renderer. Game conversion shows whether it is active. The optional Cyberpunk integration is a separate download.

## Set HDR once for each game

Save a preset for each title and choose whether to turn on Windows HDR at launch. You can start conversion automatically for SDR games and leave native HDR games untouched.

![AnyHDR game library with per-game conversion switches, source selection and launch settings](docs/profiles.png)

| Adaptive desktop gamma | Smart video playback |
| --- | --- |
| [![Desktop, video and app gamma curves](docs/desktop.png)](docs/desktop.png) | [![Smart mode with the Brave companion connected and a 10-second return to SDR](docs/video.png)](docs/video.png) |
| Set separate curves for the desktop, video and apps. AnyHDR switches the whole display to the relevant curve. | Detect native HDR and request Windows HDR for eligible RTX Video HDR playback on AC power. Choose how long to wait before returning to SDR. |

**[Download AnyHDR for Windows x64](https://github.com/Tanmaym0607/AnyHDR/releases/latest/download/AnyHDR-win-Setup.exe)** · [Release notes and checksums](https://github.com/Tanmaym0607/AnyHDR/releases/latest)

## What you can do

- **Tune individual games.** Start with Accurate / Natural, try Faithful, Balanced, Cinematic, Vivid, Punchy HDR or Vibrant, or save your own presets. Adjust paper white, peak brightness, shadow detail, gamma and highlight roll-off.
- **Protect existing HDR.** Choose passthrough for native HDR or apply optional HDR correction. Scene adaptation can reduce highlight expansion in bright scenes. Final-frame processing cannot recover details lost in SDR.
- **Automate display switching.** Enable Windows HDR on game launch independently of conversion. Choose when to return to SDR after games or videos. Other HDR requests and manual overrides take priority.
- **Switch desktop gamma by activity.** Adaptive stores separate Desktop Screen, Video and App/browser curves. One display-wide ramp applies at a time. Protected playback and game processing can suspend it. Driver response varies.
- **Watch videos.** Native HDR Only uses HDR evidence. Smart also requests Windows HDR for eligible SDR playback with RTX Video HDR configured on AC power. NVIDIA enhancement remains driver-controlled. Browser setup requires a companion.
- **Capture the processed picture.** Export matching source and converted frames as linear EXR with SDR previews. Recording compatibility depends on the recorder and capture method. Game capture may see the original frame.

## Install and play

1. Download **AnyHDR-win-Setup.exe** from this repository’s Releases. The Windows build is unsigned. Compare its SHA-256 with SHA256SUMS.txt using PowerShell: `Get-FileHash .\AnyHDR-win-Setup.exe`.
2. Run the installer. Choose your HDR display and add a game in **Profiles**. For SDR conversion, disable the game's native HDR, Windows Auto HDR and RTX HDR. If another solution already supplies HDR, select Native HDR and passthrough.
3. Launch the game windowed or borderless. Select it in **Game conversion** and switch to HDR. Use **Home** for the menu, **Ctrl+Alt+H** to toggle conversion, **Ctrl+Alt+K** to cycle presets and **Ctrl+Alt+F11** for emergency restoration. Shortcuts are configurable.
4. For browser playback, open **Video**, select the browser and follow the [companion instructions and screenshots](BROWSER_SETUP.md). Unpacked Chromium installation is manual. Firefox temporary installation expires on restart.

> **Compatibility notice:** AnyHDR is currently supported and tested on NVIDIA GPUs only. AMD and Intel GPUs are not currently supported.

## Compatibility and privacy

Use Windows 11 x64, an HDR-capable display and drivers supporting Windows Graphics Capture and D3D11. Exclusive fullscreen, protected windows, overlays, hybrid adapters and VRR can limit capture. Cross-vendor performance and physical display accuracy vary. The supplied browser companion has limited live validation across browsers and streaming sites.

Profiles and recovery data stay under `%LOCALAPPDATA%\LumaForge\HDR` for compatibility. The companion reports playback and color metadata locally. The optional userscript changes tab titles. Automatic updates contact GitHub and can be disabled in Settings.

## Build from source

On Windows x64 install the .NET 8 SDK and PowerShell 7. From a clean checkout run:

```powershell
./scripts/build.ps1 -Publish -PackageOnly
dotnet tool install vpk --tool-path .build/vpk --version 1.2.161
.build/vpk/vpk pack --packId AnyHDR --packVersion 1.0.0 --packDir artifacts/AnyHDR --mainExe AnyHDR.exe --icon src/LumaForge.App/Brand/AnyHDR.ico --outputDir Releases
```

The application and native messaging host have separate self-contained runtime folders. Keep the package together. Fork maintainers should set ANYHDR_RELEASE_REPO to their own owner/repository before building to direct updates to their releases.

## Project and support

The official home of Tanmay Mathur's distribution is [Tanmaym0607/AnyHDR](https://github.com/Tanmaym0607/AnyHDR). This project is independent of other software sharing the name.

[![GitHub Sponsors](https://img.shields.io/badge/GitHub_Sponsors-EA4AAA?logo=githubsponsors&logoColor=white)](https://github.com/sponsors/Tanmaym0607)
[![Buy Me a Coffee](https://img.shields.io/badge/Buy_Me_a_Coffee-FFDD00?logo=buymeacoffee&logoColor=black)](https://buymeacoffee.com/Tanmaym0607)

Copyright © 2026 Tanmay Mathur. Original code is licensed under [GNU GPL version 3 only](LICENSE), without warranty. See [third-party notices](THIRD_PARTY_NOTICES.md), [branding](TRADEMARK.md) and [security reporting](SECURITY.md).
