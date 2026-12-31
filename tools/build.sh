#!/bin/sh
# Builds the program (Git Bash). Trial copies must be closed first: they lock the exe.
cd "$(dirname "$0")/.." && DOTNET_ROOT="${DOTNET_ROOT:-D:\\Tools\\dotnet}" "${DOTNET:-/d/Tools/dotnet/dotnet.exe}" build src/WriteLark.App -c Release --nologo -v q --artifacts-path artifacts/app 2>&1 | grep -E "error|warn" | sort -u | cut -c1-240 | head -${1:-12}
