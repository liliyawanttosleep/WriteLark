#!/bin/sh
# Opens Word or a plain text window on the invisible desktop and lets a running trial copy watch it: desk.sh <data folder> word|text|rich
# Afterwards: python tools/ui.py <data>/rig <command> (type, set, get, caret, select, undo, bold ..., see tools/DeskRig); end Word with "close", then "quit".
cd "$(dirname "$0")/.."; r="$1/rig"; mkdir -p "$r"; python tools/ui.py "$r" quit >/dev/null 2>&1 & wait; rm -f "$r"/ui-*.json
powershell -NoProfile -Command "\$env:DOTNET_ROOT='D:\\Tools\\dotnet'; & \"\$env:USERPROFILE\\.claude\\standards\\tools\\bg.ps1\" 'D:\\WriteLark\\artifacts\\rig\\bin\\DeskRig\\release\\DeskRig.exe' '$(cd "$r" && pwd -W)'" >/dev/null
case "$2" in word) a=$(python -c "import sys;sys.path.insert(0,'tools');import ui,os;print(ui.call(os.path.abspath('$r'),'word',timeout=60))");; *) a=$(python tools/ui.py "$r" form "$2" Note);; esac
echo "$a"; python tools/ui.py "$1" watch "${a%% *}"
