#!/usr/bin/env bash
# The one way the suite runs the strict JSON reader (jsonwalk.awk): sourced by lib.sh and coverage.sh; it runs nothing
# by itself. json_walk <mode> reads a document on standard input and prints what jsonwalk.awk prints. A document that
# is not valid UTF-8, and a reader that cannot run or fails, give the one line "!MALFORMED <reason>" like any broken
# document, so that no consumer can take a failed reader for an empty answer.

JSONWALK_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
readonly JSONWALK_DIR

json_walk() {
  local doc out
  doc="$(mktemp)" || { echo '!MALFORMED the reader could not make a scratch file'; return 0; }
  cat > "$doc"
  if ! iconv -f UTF-8 -t UTF-8 < "$doc" > /dev/null 2>&1; then
    echo '!MALFORMED the document is not valid UTF-8'
  elif out="$(LC_ALL=C awk -v mode="$1" -f "$JSONWALK_DIR/jsonwalk.awk" < "$doc")"; then
    printf '%s\n' "$out"
  else
    echo '!MALFORMED the reader failed'
  fi
  rm -f "$doc"
}
