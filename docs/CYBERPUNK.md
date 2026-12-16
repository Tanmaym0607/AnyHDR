# AnyHDR for Cyberpunk 2077

## Choose one rendering path

| Goal | Game setup | AnyHDR |
| --- | --- | --- |
| Keep RenoDX | Keep your current game and RenoDX settings | Leave Advanced HDR off. AnyHDR detects a local RenoDX add-on and bypasses conversion. |
| Use native HDR | Enable HDR in the game with no HDR add-on | Select native passthrough. Use native correction only for a confirmed HDR source. |
| Keep the SDR grade with brighter reflections | Use SDR in a borderless window with other HDR enhancements off | Select **Reference HDR** in Game conversion. Windows HDR must be active. |
| Process scene colour in the game | Use the optional add-on below with Windows HDR and HDR10 PQ in the game | Select **Use Advanced HDR when available** on this game’s profile. |

**Reference HDR** uses 160 nit paper white and a 450 nit peak by default. Its neutral base preserves the sRGB response below the 72% linear highlight threshold. It scales extra brightness using the surrounding luminance at two distances and the existing scene adaptation. A bright window covering many pixels should stay near paper white. An isolated reflection can use the available headroom. The detector uses local image contrast, so small white text can also receive a boost. A uniform white or black patch already clipped in the SDR source contains no recoverable texture.

**Advanced HDR** changes the scene colour lookup table (LUT) that the game builds before the final HDR output. The game still handles exposure, grading, compositing and its UI. The curve maps luminance with a soft shoulder and compresses colour near the gamut boundary. A LUT sees colour values, not object identity or the size of a reflection. Some later effects and HUD elements can exceed the selected peak.

## Optional integration

The separate package is for the tested Steam Cyberpunk 2077 2.51 executable, DX12 and the existing game-local ReShade 6.8.0.2155 installation with add-on support. The game SHA-256 must match `D9E567071CF23B4D7BA2CC6C2E9C2333DA43292ABA3A5A5405C4752B90D299B2`. Updated builds remain locked until validated. AnyHDR does not install ReShade, modify game files on startup or manage third-party mods.

1. Close the game. If you want to keep using RenoDX, leave the optional AnyHDR add-on uninstalled. To switch, first back up your settings and move the RenoDX add-on outside the ReShade add-on search path. A present `renodx*.addon64` beside the executable blocks AnyHDR even if its preset is off.
2. Copy only `AnyHDR.Cyberpunk.addon64` from the separate package into `Cyberpunk 2077/bin/x64` beside the tested ReShade `dxgi.dll`. Enable Windows HDR and choose HDR10 PQ in Cyberpunk. Restart the game after installing the add-on.
3. In **Profiles**, select the saved game, check the executable path, then select **Use Advanced HDR when available** and confirm. Passthrough, disabled conversion, gamma-only mode and other HDR enhancement profiles block activation. The global conversion switch and automatic start settings still apply.
4. Check **Game conversion** for the active path. The add-on acknowledges a replacement only after the game binds its scene LUT pipeline with a PQ swap chain. If the signal is missing, leave the game's output alone and verify the build and configuration.
5. For the tested panel use 160 nit white and 450 nit peak. The add-on selects 160 or 200 nit white at a threshold of 180. It selects the highest available peak from 450, 600 and 1,000 that fits both the preset and configured display limit. Without a display limit it defaults to at most 450. Below 450 it suspends. The game’s own reported ceiling also constrains the LUT. The other image controls belong to external conversion.
6. Choose **Original**, stop conversion or revoke the profile permission to return to the game’s renderer. An expired session stops new replacements within 2.5 seconds of the last update when frames are being presented. To remove the add-on completely, close the game, move the AnyHDR add-on out of its directory and restore your previous add-on if desired.

Compatibility checks use the executable, known restricted titles and local installation markers. These checks cannot determine a publisher’s policy or guarantee that a game permits overlays. Never install game add-ons for protected titles. With an unknown or restricted game, AnyHDR only offers external conversion where capture is available and permitted.

## Building the add-on

Build the normal app with `./scripts/build.ps1 -Publish`. The optional native build is separate. Supply the [ReShade SDK](https://github.com/crosire/reshade/tree/18deaa52de0c425a78b329e9cb3c497281cd00ec) and [RenoDX shader sources](https://github.com/clshortfuse/renodx/tree/bfdb52d3c75a943690ab8eb9e6716bc2ed509492) as Git checkouts pinned to the revisions in `scripts/build-cyberpunk.ps1`. Pass their paths with `-Sdk` and `-Reference`, DXC with `-Dxc` and llvm-mingw clang++ with `-Compiler`. The build creates a separate package under `artifacts/AnyHDR-Cyberpunk`. The compiled shader adapts RenoDX's MIT-licensed game interface and grading code. The RenoDX runtime is unnecessary. Both license notices travel with the package.
