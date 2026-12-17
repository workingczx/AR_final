#!/bin/zsh
set -eu
cd "${0:A:h}"
PYTHON="${QUEST_PYTHON:-$HOME/miniconda3/envs/ct_update/bin/python}"
ADB="${ADB:-/Applications/Unity/Hub/Editor/6000.6.10f1/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb}"
if [[ ! -x "$ADB" ]]; then ADB="$(command -v adb)" ; fi
if [[ ! -x "$PYTHON" ]]; then PYTHON="$(command -v python3)" ; fi
"$ADB" get-state
echo "Open Virtual Endoscope Auto Registration. Use Register manikin, probe B1-B4 and Confirm."
echo "Keep head and base visible. Move slowly on a level table. Ctrl+C stops."
exec "$PYTHON" -B -u tools/hybrid_head.py --adb "$ADB" --resources unity/Assets/Resources --out "$HOME/Library/Logs/AR-Sinus-Surgery/$(date +%Y%m%d-%H%M%S)" --seconds 1800 "$@"
