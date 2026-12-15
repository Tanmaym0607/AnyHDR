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
