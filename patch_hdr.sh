#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
GAME="${2:-$HOME/Library/Application Support/CrossOver/Bottles/Steam/drive_c/Program Files (x86)/Steam/steamapps/common/Nuclear Option}"
python3 hdr_patch.py "${1:-check}" "$GAME"
