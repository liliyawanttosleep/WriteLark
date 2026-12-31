#!/bin/sh
# All test sentences in one table: eval_all.sh. One after the other, because they share the graphics card.
cd "$(dirname "$0")/.." && export DOTNET_ROOT="${DOTNET_ROOT:-D:\\Tools\\dotnet}" WL_ROOT="$(pwd -W 2>/dev/null || pwd)"
"${DOTNET:-/d/Tools/dotnet/dotnet.exe}" build tools/Eval -c Release --nologo -v q --artifacts-path artifacts/eval 2>&1 | grep -E " error " | sort -u | cut -c1-220 | head -5
run() { artifacts/eval/bin/Eval/release/Eval.exe -v --errors "$2" --clean "$3" > "artifacts/reports/$1.txt" 2>&1; grep -E "^==" "artifacts/reports/$1.txt" | sed "s/^==/$1/"; }
run roles tests/corpus/roles_errors.txt tests/corpus/roles_clean.txt; [ "$1" = roles ] && exit
run own tests/corpus/errors.txt tests/corpus/clean.txt; run heldout tests/corpus/heldout_errors.txt tests/corpus/heldout_clean.txt; [ -d data/blind ] && run blind data/blind/errors.txt data/blind/clean.txt
