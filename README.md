# Nuclear Option XDR

Native HDR for Nuclear Option 0.35, with extended ACES highlights, independent HUD and menu brightness, and live calibration. Developed on Apple Silicon using CrossOver and an XDR display.

## Quick start

1. Install [BepInEx 5 Mono](https://github.com/BepInEx/BepInEx/releases) (64-bit) in Nuclear Option and launch the game once. Close it.
2. Download `NuclearOptionXDR-1.1.0.zip` from [Releases](https://github.com/IntergalacticCorgi/NuclearOptionXDR/releases), then extract it into `BepInEx/plugins/NuclearOptionXDR/` inside the game folder.
3. Enable HDR in your display environment. With the game closed, run the included HDR setup script (requires Python 3). On macOS, open Terminal in the extracted plugin folder:

   ```bash
   bash setup_hdr.sh
   ```

   For a custom game location, pass its path: `bash setup_hdr.sh "/path/to/Nuclear Option"`. On Windows, run `python setup_hdr.py "C:\path\to\Nuclear Option"` from the plugin folder.
4. Launch the game, enter a mission and press **H**. Press **Ctrl+Shift+/** to open calibration. Adjust the sliders to suit your display.

| Key | Action |
| --- | --- |
| H | Toggle HDR |
| Ctrl+Shift+/ | Calibration menu |
| F9 | Return to SDR |

Settings are saved in `BepInEx/config/local.nuclearoption.xdr.cfg`. Returning to the main menu restores SDR automatically.

## Default calibration

Helmet HUD 2.5x, cockpit instruments 0.65x, overlay 2x, menu and map 2x. Reference white 500 nits, peak 1600 nits, base trim 0.8. Auxiliary render-texture cameras are excluded by default. Existing settings are retained; use Reset calibration to apply these defaults.

## Compatibility

Tested on Nuclear Option 0.35, Unity 6000.3.28f1, Direct3D 11 through CrossOver on Apple Silicon. Native Windows and other configurations are not yet verified. The setup script only patches known game asset hashes, creates a backup and refuses unknown versions. If Steam updates the game, do not bypass this check. Older game versions should use the corresponding older XDR release.

## Uninstall

Close the game. From the plugin folder run `bash patch_hdr.sh restore` (or `python hdr_patch.py restore "C:\path\to\Nuclear Option"` on Windows), then remove the plugin folder. For custom macOS paths, append the game path to the restore command. Steam file verification can restore original game assets if necessary. Remove the XDR configuration only if you want to discard calibration.

## Build from source

Requires Python 3, .NET SDK, Unity 6000.3.28f1 with Windows Build Support, and a local game installation with BepInEx 5 Mono. On macOS run `bash build_shader.sh && bash install.sh` (pass a custom game path to `install.sh` if needed), then `bash setup_hdr.sh` to enable FP16 HDR. Set `UNITY` to override the editor executable. Run `bash package_release.sh` to generate the compiled release ZIP and NOMNOM metadata. See [PUBLISHING.md](PUBLISHING.md).

Unofficial community mod by IntergalacticCorgi. [MIT licence](LICENSE).
