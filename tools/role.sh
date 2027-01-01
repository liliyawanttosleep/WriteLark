#!/bin/sh
# Starts the packaged program for one tester with the shared model (tools/shared_model.py must be running): role.sh <data folder>
cd "$(dirname "$0")/.." && mkdir -p "$1" && WRITELARK_TRIAL_MODEL=http://127.0.0.1:18480 python tools/start.py "$1" "${WRITELARK_PROGRAM:-artifacts/release021}/WriteLark.exe"
