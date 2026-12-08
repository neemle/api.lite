#!/usr/bin/env bash
# APIL-25 FULL round 4 (reviewer artifact A03, ChatGPT; attachment a7dcc57d of APIL-25, placed by the TL, section 803).
# A protected regression guard of section 803.8: never weakened or deleted; the harness is fixed, not this file.
# Edits to the reviewer's text, all of them: this header, and the line H=... (the folder above guards/; HARNESS_DIR
# still overrides it), because the reviewer's default docker/test/curl is relative to the repository root.
set -uo pipefail
H="$(cd "${HARNESS_DIR:-$(dirname "${BASH_SOURCE[0]}")/..}" && pwd)" || exit 2
D="$(mktemp -d)" || exit 2
trap 'rm -rf -- "$D"' EXIT
export TMPDIR="$D"
source "$H/proc.sh" || exit 2
mkdir -p "$D/proc/net" "$D/proc/4242/fd" || exit 2
printf '%s\n' \
  '0: 0100007F:13E0 00000000:0000 0A 00000000:00000000 00:00000000 00000000 1000 0 111 1' \
  > "$D/proc/net/tcp"
ln -s 'socket:[111]' "$D/proc/4242/fd/3" || exit 2
if ! owns_address 4242 127.0.0.1 5088 "$D/proc"; then
  echo 'ARTIFACT-A03 ERROR: genuine socket fixture was refused' >&2
  exit 2
fi
rm "$D/proc/4242/fd/3" || exit 2
touch "$D/regular-socket:[111]" || exit 2
ln -s "$D/regular-socket:[111]" "$D/proc/4242/fd/3" || exit 2
if owns_address 4242 127.0.0.1 5088 "$D/proc"; then
  echo 'ARTIFACT-A03 FAIL: a regular-file descriptor was accepted as ownership of a listening socket'
  exit 1
fi
echo 'ARTIFACT-A03 OK'
exit 0
