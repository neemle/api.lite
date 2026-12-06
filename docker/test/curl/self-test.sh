#!/usr/bin/env bash
# Step "self-test" of stage curl-dev: the self-tests of the harness (two files) and of the coverage check, all run to
# the end so that one report lists every plant that was not refused, then the status is 1 when any run failed.
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
status=0
bash "$here/harness-selftest.sh" || status=1
bash "$here/plumbing-selftest.sh" || status=1
bash "$here/coverage-selftest.sh" || status=1
exit "$status"
