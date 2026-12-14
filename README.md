# Nuclear Option XDR

Native scene-derived HDR for Nuclear Option, preserving original ACES grading and extending highlights. Includes HDR-compatible HUD, map and menus, independent UI brightness and SDR recovery on mission exit.

Author: Mostly ChatGPT. MIT licensed. Unofficial community mod.

> [!IMPORTANT]
> Back up `NuclearOption_Data/boot.config`, then set `hdr-display-enabled=1` (replace any existing entry).

## Installation (compiled release)

Requires BepInEx 5 Mono. Close the game. Extract the release ZIP into `BepInEx/plugins/NuclearOptionXDR/` (or install through a compatible mod manager once listed). Both `NuclearOptionXDR.dll` and `xdrshader` must be in that directory.

Back up `NuclearOption_Data/boot.config`, then set `hdr-display-enabled=1` (replace any existing entry). This is required before launching Unity; the mod manager archive does not edit game files. Enable HDR in your display/translation environment. Launch the game and press H in a mission. Existing calibration is preserved. To opt into automatic activation set `AutoEnableOnLaunch = true` under `[HDR]` in `BepInEx/config/local.nuclearoption.xdr.cfg` after first launch.

Controls: H toggles HDR; Ctrl+Shift+/ opens calibration; F9 restores SDR. Main menu uses SDR.

## Compatibility

Developed on Apple Silicon with CrossOver and Liquid Retina XDR, Nuclear Option 0.34.6. Native Windows and this release candidate require testing. Defaults are calibrated for the developer's display; adjust for yours.

## Build from source (macOS)

Install .NET SDK, Unity 2022.3.62f2 with Windows Build Support, and BepInEx 5 Mono in a local game installation. Game assemblies are referenced locally, not distributed. With the game closed run `bash install.sh "/path/to/Nuclear Option"`. This developer installer compiles and installs the mod, backs up existing configuration and enables the Unity HDR flag. Set UNITY to the editor executable if needed.

Run `bash package_release.sh` after a successful build to generate the release archive and NOMNOM manifest. See PUBLISHING.md.

## Uninstall

Close the game, remove the plugin directory and optionally its configuration. Restore the backed-up HDR flag in boot.config if no other mod needs it; preserve unrelated game updates.
