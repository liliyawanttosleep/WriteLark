#!/bin/sh
# Browser tests: e2e.sh <data folder> [part of a test name]. Starts and ends its own trial copy.
# WRITELARK_PROGRAM=<folder> tests a published copy instead of the build.
cd "$(dirname "$0")/.."; [ -n "$RUNNING" ] || python tools/start.py "$1" ${WRITELARK_PROGRAM:+"$WRITELARK_PROGRAM/WriteLark.exe"} >/dev/null || exit 2
python "${CHROME_GATE:-E:/wall_eng/_公共模板/engine/dev/tests/chrome_profile.py}" run -- node tests/extension/e2e.mjs "$1" "$2"; code=$?
[ -n "$KEEP" ] || python tools/ui.py "$1" quit; exit $code
