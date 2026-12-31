#!/bin/sh
# Unit tests of both projects, side by side.
cd "$(dirname "$0")/.."; export DOTNET_ROOT="${DOTNET_ROOT:-D:\\Tools\\dotnet}"; D="${DOTNET:-/d/Tools/dotnet/dotnet.exe}"
run() { "$D" test tests/WriteLark.$1.Tests --nologo -v q --artifacts-path artifacts/$2 2>&1 | grep -E "error|Failed|失败|已通过|Passed!|Assert|Expected|Actual|\.cs:line|行号" | sort -u | cut -c1-260 | head -30; }
run Core coretests & run App apptests & wait
