# AnyHDR 1.1.1

Desktop → Adaptive now keeps the video gamma curve for five seconds after playback pauses or stops. Choose Immediate, 3, 5, 10, 30 or 60 seconds per display. Resuming playback cancels the countdown. The Windows HDR return delay remains separate.

# AnyHDR 1.1.0

### Better control over bright highlights

- Choose **Reference HDR** in Game conversion to keep shadows and midtones close to SDR. Small reflections can shine while large white areas stay closer to paper white. You can also turn on **Reserve peak brightness for small highlights** in your own preset.
- Existing custom presets keep their settings. Detail already lost to clipping in the original SDR image cannot be recovered.

### Per-game rendering

- **Profiles → Use Advanced HDR when available** saves your preference after a warning. Game conversion shows the active renderer and explains when Advanced HDR is inactive. Unsupported games keep their existing processing mode.
- **Cyberpunk 2077** has an optional scene rendering add-on for the supported Steam 2.51 build with HDR10 PQ and ReShade 6.8.0.2155. It requires a separate installation. [Read the compatibility and setup guide](https://github.com/Tanmaym0607/AnyHDR/blob/v1.1.0/docs/CYBERPUNK.md).
- GTA V Story Mode profiles offer external SDR conversion or native HDR correction. AnyHDR cannot distinguish Story Mode from GTA Online. Protected games cannot activate in-game processing.
- AnyHDR skips conversion when it detects a local RenoDX add-on and pauses SDR expansion if it repeatedly sees brightness above SDR white, including in forced SDR mode.

### Frame export

Frame export now includes three linear EXR files showing the source, processed image and result after display limiting. Use them to see where detail changes before Windows presents the image.

### Updating

Installed copies with automatic updates enabled can download 1.1.0 in the background. Exit AnyHDR from the tray to apply a staged update. For a manual installation, download **AnyHDR-win-Setup.exe**. The Windows binaries are unsigned.

# AnyHDR 1.0.3

- Pause desktop gamma, game conversion and automatic HDR requests during detected camera use. Windows Camera and webcam activity reported by Windows are supported on a best-effort basis.
- With Run AnyHDR on Windows startup enabled, choose whether to turn on Windows HDR at sign-in. Off starts the selected display in SDR. Opening AnyHDR manually leaves the display alone.
- Cycle through saved presets without getting stuck in the Custom editor. Queue shortcut presses during game HDR activation.
- Honor the native HDR video battery preference independently of RTX Video HDR, which remains AC only.

# AnyHDR 1.0.2

Windows sign-in now follows Start minimized. AnyHDR repairs missing startup entries when enabled and retries failed update checks after 30 minutes. Includes desktop gamma recovery. Exit AnyHDR from the tray before manually reinstalling.

# AnyHDR 1.0.1

Desktop gamma now restores saved calibration after an interrupted session. If Windows HDR has changed, open Desktop and choose whether to keep the current state or restore the previous one. Gamma correction requires Windows HDR to be on. The update also includes clearer game source labels and the official GitHub link.

# AnyHDR 1.0

Version 1.0.0 · First public Windows x64 release by Tanmay Mathur.

- GPU SDR-to-HDR processing, HDR correction and passthrough with per-game profiles and saved image presets.
- Automatic Windows HDR management, configurable shortcuts, desktop gamma curves and power policies.
- Browser Companion 0.6.3, local video handling, frame export and recording compatibility settings.

Download AnyHDR-win-Setup.exe. The binaries are unsigned. Verify against SHA256SUMS.txt. The full NuGet package and releases.win.json serve automatic updates. Browser setup requires manual installation. Driver, display and capture support vary.

[Corresponding source and build instructions](https://github.com/Tanmaym0607/AnyHDR/tree/v1.0.0)
