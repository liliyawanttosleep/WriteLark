#!/bin/sh
# A browser session from a list of steps: browse.sh <data folder of a running trial copy> <steps.json>. See tests/extension/drive.mjs. Waits its turn: one Chrome test at a time on this computer.
cd "$(dirname "$0")/.." && WRITELARK_PROGRAM="${WRITELARK_PROGRAM:-D:/WriteLark/artifacts/release020}" python "${CHROME_GATE:-E:/wall_eng/_公共模板/engine/dev/tests/chrome_profile.py}" run -- node tests/extension/drive.mjs "$1" "$2"
