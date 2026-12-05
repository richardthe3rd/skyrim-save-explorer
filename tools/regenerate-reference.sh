#!/usr/bin/env bash
# Regenerate testdata/reference/ from the Python reference decoder in tools/python
# (essdecode + explorer_data.py). Run after changing the Python decoder; the C# regression
# tests then check the port against the new output, and CI fails if this was not run.
#
#     tools/regenerate-reference.sh
set -euo pipefail
repo="$(cd "$(dirname "$0")/.." && pwd)"
py_tools="$repo/tools/python"
for save in "$repo"/testdata/saves/*.ess; do
  name="$(basename "$save" .ess)"
  python3 -I "$py_tools/decode_save.py" "$save" --type all --compact \
    | gzip -9n > "$repo/testdata/reference/$name.decode.json.gz"
  python3 -I "$py_tools/explorer_data.py" "$save" \
    | gzip -9n > "$repo/testdata/reference/$name.explorer.json.gz"
done
