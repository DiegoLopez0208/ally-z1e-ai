#!/usr/bin/env bash
# Usage: pack.sh <installer.exe> <Velopack Setup.exe> <output.exe>
# The installer carries the Velopack setup after its own bytes, followed by the size in 16 hex digits.
set -euo pipefail
{ cat "$1" "$2"; printf '%016x' "$(wc -c < "$2")"; } > "$3"
