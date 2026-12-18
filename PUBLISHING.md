# Publishing v1.1.0

On the tested macOS development machine, with the game closed:

```bash
bash build_shader.sh && bash install.sh && bash package_release.sh
```

Test the resulting DLL and shader in game, including H, calibration, flight HUD, menus, F9 and mission exit. Commit the source files to IntergalacticCorgi/NuclearOptionXDR and tag v1.1.0. Create a GitHub release for that tag and attach `dist/NuclearOptionXDR-1.1.0.zip`. The generated `dist/NuclearOptionXDR.json` is the NOMNOM metadata candidate; verify it against current NOMNOM requirements before submitting. Mod manager installation alone does not apply the required game asset patch.

Do not publish local game assemblies, logs, Unity caches, or the original game asset backup.
