# Publishing v1.0.3

1. Build with `bash install.sh "/path/to/Nuclear Option"` and test the installed plugin, fresh install, upgrade, HUD, map, mission exit and re-entry. Confirm plugin log reports 1.0.3. Run `bash package_release.sh` (requires Python 3).
2. Create public repository IntergalacticCorgi/NuclearOptionXDR. Commit this source tree, excluding ignored files. Do not commit proprietary game assemblies. Tag the exact tested source `v1.0.3`.
3. Publish GitHub release v1.0.3 with `dist/NuclearOptionXDR-1.0.3.zip` as the sole uploaded asset. Verify the release hash matches the generated manifest. GitHub-generated source archives are separate.
4. Fork https://github.com/KopterBuzz/NOMNOM, copy `dist/NuclearOptionXDR.json` into `modManifests/`, commit and submit a PR to main. Do not submit nomnom-template.json (its hash is intentionally incomplete). Wait for automated validation and human approval.

The mod manager does not run the developer installer; document the required boot.config edit in the release notes. Verify actual NOMM extraction layout before submission. Native Windows compatibility is untested.
