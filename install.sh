#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
GAME="$(cd "${1:?Supply the Nuclear Option game directory}" && pwd)"
DEST="$GAME/BepInEx/plugins/NuclearOptionXDR"
CFG="$GAME/BepInEx/config/local.nuclearoption.xdr.cfg"
[ -f "$GAME/BepInEx/core/BepInEx.dll" ] && [ -f "$GAME/BepInEx/core/0Harmony.dll" ] || { echo 'Install BepInEx 5 Mono first.'; exit 1; }
command -v dotnet >/dev/null || { echo 'Install the .NET SDK first.'; exit 1; }
FRESH=0
if [ -f "$DEST/NuclearOptionXDR.dll" ]; then echo 'Existing XDR installation detected: upgrade'; elif [ -f "$CFG" ] || [ -f "$DEST/xdrshader" ]; then echo 'Partial installation detected: repair'; else FRESH=1; echo 'Fresh XDR installation detected'; fi
BOOT="$GAME/NuclearOption_Data/boot.config"
[ -f "$BOOT" ] || { echo "Missing game boot.config: $BOOT"; exit 1; }
[ -w "$BOOT" ] && [ -w "$(dirname "$BOOT")" ] || { echo 'Game boot.config is not writable'; exit 1; }
if [ -f "$CFG" ]; then
  BACKUP="$CFG.backup-$(date +%Y%m%d-%H%M%S)-$$"
  cp -p "$CFG" "$BACKUP"
  echo "Existing calibration preserved; backup: $BACKUP"
fi
# Fingerprint all shader build inputs, not the plugin version.
KEY=$(find ShaderProject/Assets ShaderProject/Packages ShaderProject/ProjectSettings -type f ! -name '*.meta' -print | LC_ALL=C sort | while IFS= read -r f; do shasum -a 256 "$f"; done | shasum -a 256 | awk '{print $1}')
valid_bundle() { [ -f "$1" ] && [ "$(head -c 7 "$1")" = UnityFS ]; }
if [ "${XDR_FORCE_SHADER:-0}" != 1 ] && valid_bundle "$DEST/xdrshader" && [ -f "$DEST/xdrshader.inputs" ] && [ "$(cat "$DEST/xdrshader.inputs")" = "$KEY $(shasum -a 256 "$DEST/xdrshader" | awk '{print $1}')" ]; then
  echo 'Compatible installed shader bundle detected; skipping Unity.'
  cp "$DEST/xdrshader" xdrshader
  bash build.sh "$GAME"
else
  echo 'Shader bundle missing, changed or unverified; compiling with Unity.'
  bash build_shader.sh "$GAME"
fi
printf '%s %s\n' "$KEY" "$(shasum -a 256 "$DEST/xdrshader" | awk '{print $1}')" > "$DEST/xdrshader.inputs"
# Unity must advertise HDR support even on upgrades after a game update.
if ! grep -qx 'hdr-display-enabled=1' "$BOOT" || [ "$(grep -c '^hdr-display-enabled=' "$BOOT" || true)" != 1 ]; then
  cp -p "$BOOT" "$BOOT.backup-$(date +%Y%m%d-%H%M%S)-$$"
  TMP=$(mktemp "$BOOT.XXXXXX")
  cp -p "$BOOT" "$TMP"
  awk 'BEGIN{done=0} /^hdr-display-enabled=/{if(!done) print "hdr-display-enabled=1"; done=1; next} {print} END{if(!done) print "hdr-display-enabled=1"}' "$BOOT" > "$TMP"
  mv "$TMP" "$BOOT"
  echo 'Enabled Unity HDR display support in boot.config (backup saved).'
fi
if [ "$FRESH" = 1 ] && [ ! -e "$CFG" ]; then
  mkdir -p "$(dirname "$CFG")"
  (set -o noclobber; cat > "$CFG" <<'EOF'
[HDR]
AutoEnableOnLaunch = true
AutoMenuSDR = false
Release100Applied = true

[Calibration]
Enabled = true
PaperWhiteNits = 500
PeakNits = 1600
GradingMode = 1

[SDRMatch]
ReferenceWhiteNits = 500
BaseScale = 0.8
AutoBaseScale = true
OriginalACES = true
LiveSDRLut = true
Reference137Applied = true

[DirectLUT]
Enabled = true
Mode = 2
Calibration139Applied = true
Calibration140Applied = true

[SceneHDR]
HighlightGain = 1
HighlightThreshold = 0.7
HighlightTransition = 1
SceneWeight = 1
Alignment134Applied = true

[UI]
RepairMode = 2
MaterialAlphaRepair = true
MixedUIBlackCorrection = false
Migration147 = true
Repair144Applied = true
EOF
  )
  echo 'Created fresh HDR configuration; HDR will activate in missions.'
fi
echo 'Installation complete.' 
