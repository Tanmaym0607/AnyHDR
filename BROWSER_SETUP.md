# AnyHDR browser installation guide

## Connect your browser

1. Keep AnyHDR running. Open Video and choose Native HDR Only or Smart. Off disables browser requests.
2. Pick the browser you use. AnyHDR preselects the Windows default. This choice only controls setup. You can connect multiple browsers.
3. Click Install extension. AnyHDR enables the companion, registers its Windows host for your account and copies the installation path. If an official listing opens, confirm installation there and skip the manual steps.

![Browser setup in the Video tab](docs/browser-setup.png)

## Finish installation in the browser

If the browser opens a blank tab, enter the address below in its address bar.

- Brave — brave://extensions
- Chrome — chrome://extensions
- Edge — edge://extensions

Enable Developer mode. Choose Load unpacked, paste the copied folder path in the folder picker and select it. If the extension is already installed, click Reload. Keep the AnyHDR folder in place.

Firefox — open about:debugging#/runtime/this-firefox and choose Load Temporary Add-on. Paste the copied manifest path. Repeat after a Firefox restart until a signed extension is available.

Other Chromium browsers — choose Other Chromium and open the browser's extensions page manually. Use Load unpacked if supported. This option uses the shared Chrome host registration. Browsers with a separate host registry or restricted extension support may need the userscript.

## Check playback

Reload your video tab. Look for Connected in AnyHDR, then start playback. On sites other than YouTube, open the extension and choose Detect video on this page. Grant access only on sites you want to monitor. Embedded or protected video may be inaccessible.

Native HDR Only needs HDR evidence. HDR format available means a source offers HDR, even if the currently playing stream is SDR. If YouTube hides formats, try Check for hidden YouTube HDR formats under Advanced video settings.

Smart also requests Windows HDR for eligible SDR playback with RTX Video HDR configured in NVIDIA settings, AC power connected and Energy Saver off. Windows HDR being active does not prove NVIDIA enhancement is running.

## Troubleshooting and optional userscript

![Advanced browser settings](docs/browser-advanced.png)

If disconnected, check Advanced browser settings → Use the native browser companion. Click Install extension again to repair registration, reload the extension and reload your tab. If connected, Repair connection repeats setup. Allow up to 90 seconds for a stale connection to expire. Check Settings → HDR automation and Power & Battery if activation is paused.

For a fallback, install a userscript manager such as Tampermonkey from https://www.tampermonkey.net/. In Chromium, enable Allow User Scripts if required. Under Advanced browser settings choose Copy userscript and enable markers. Create a new script, replace the template with the copied text, save and reload the video. The script marks visible HTTPS video tabs in their titles and may miss hidden HDR formats. It does not connect the native companion.

## Remove

Remove the extension in your browser and disable the companion in AnyHDR if no browsers need it. Remove the optional script in the userscript manager and turn off playback markers under Advanced video settings.
