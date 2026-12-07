#!/usr/bin/env bash
# Step "self-test" of stage curl-dev: the self-tests of the harness (three files), of the coverage check and of the
# cyclomatic limit of the awk walkers, then the regression guards of the reviewer's artifacts (guards/), all run to the
# end so that one report lists every plant that was not refused, then the status is 1 when any run failed. Each runs
# with a TMPDIR of its own, which must be empty afterwards: a self-test leaves nothing behind (A10).
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
status=0

# step <script>: the script, then the check that it left nothing in its TMPDIR.
step() {
  local scratch left
  scratch="$(mktemp -d)" || { echo "self-test: cannot make a scratch folder" >&2; status=1; return; }
  TMPDIR="$scratch" bash "$1" || status=1
  left="$(find "$scratch" -mindepth 1 | wc -l | tr -d ' ')"
  if [ "$left" -ne 0 ]; then
    echo "self-test: FAILED ${1##*/} left $left file(s) or folder(s) behind in its TMPDIR"
    status=1
  fi
  rm -rf "$scratch"
}

echo "self-test: awk is $(command -v awk) ($({ awk -W version || awk --version; } < /dev/null 2>&1 | head -n 1))"
step "$here/harness-selftest.sh"
step "$here/plumbing-selftest.sh"
step "$here/round4-selftest.sh"
step "$here/coverage-selftest.sh"
step "$here/cyclomatic-selftest.sh"
step "$here/guards/run-guards.sh"
exit "$status"
