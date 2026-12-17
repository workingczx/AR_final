#!/bin/zsh
set -eu
cd "${0:A:h}"
PYTHON="${QUEST_PYTHON:-$HOME/miniconda3/envs/ct_update/bin/python}"
ADB="${ADB:-/Applications/Unity/Hub/Editor/6000.6.10f1/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb}"
if [[ ! -x "$ADB" ]]; then ADB="$(command -v adb)" ; fi
if [[ ! -x "$PYTHON" ]]; then PYTHON="$(command -v python3)" ; fi
"$ADB" get-state
echo "Open Virtual Endoscope Auto Registration. Keep the print still on a level table."
echo "Center the head and base. Hold for 6 seconds per view. Ctrl+C stops."
exec "$PYTHON" -B -u tools/monitor_auto_head.py --adb "$ADB" --resources unity/Assets/Resources --out "$HOME/Library/Logs/AR-Sinus-Surgery/$(date +%Y%m%d-%H%M%S)" --seconds 300 "$@"
