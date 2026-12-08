#!/usr/bin/env bash
# Provenance: APIL-21, the test image tag of docker/test/run.sh (strengthened in FULL round 2: the whole tag is
# compared with one computed here another way).
# Outside CI every worktree builds and runs its own tag, so runs from different worktrees cannot re-tag each other's
# image; in CI (CI=true) the name is the stable apilite-test:local; one run uses one tag for every container it starts.
# No Docker daemon is used: a function stands in for docker and records the image each call names.
set -euo pipefail

if [ "$EUID" -eq 0 ]; then
  echo "Run this test as a non-root container user." >&2
  exit 2
fi

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
sha48_root=/tmp/apil21-sha48-review
trap 'rm -rf "$fixture" "$sha48_root"' EXIT
# shellcheck source=tests/shell/lib/apil21-fake-docker.bash
source "$repo/tests/shell/lib/apil21-fake-docker.bash"

failures=0
fail() {
  echo "FAIL: $*" >&2
  failures=$((failures + 1))
}

# image_of <repo> <ci>: runs the unit stage there; prints the one image every docker call of the run named. Fails when
# run.sh did not exit 0, when no call was recorded, or when the calls named more than one image.
image_of() {
  run_sh "$1" "$2" unit || { echo "run.sh failed: $(tail -n 3 "$fixture/run.log")" >&2; return 1; }
  [ -s "$APIL21_RECORD" ] || { echo "no docker call recorded" >&2; return 1; }
  local distinct
  distinct="$(awk -F '\t' '$1 == "compose" || $1 == "run" {print $2}' "$APIL21_RECORD" | sort -u)"
  if [ "$(printf '%s\n' "$distinct" | wc -l)" -ne 1 ]; then
    echo "one run named several images: $distinct" >&2
    return 1
  fi
  printf '%s\n' "$distinct"
}

# check_tag <label> <repo> <ci>: the run's tag is exactly the one computed independently.
check_tag() {
  local got want
  got="$(image_of "$2" "$3")" || { fail "$1: $got"; return 0; }
  want="$(expected_tag "$2")"
  [ "$got" = "$want" ] || fail "$1: got '$got', expected '$want'"
}

make_repo "$fixture/a" worktree-one
one="$made_repo"
make_repo "$fixture/b" worktree-two
two="$made_repo"

# Outside CI, whatever CI holds besides the exact word true: the tag of the worktree, the same one twice, another one
# for another worktree, never the shared name.
for ci in unset "" false 1 True; do
  check_tag "CI='$ci' worktree-one" "$one" "$ci"
  check_tag "CI='$ci' worktree-two" "$two" "$ci"
  [ "$(expected_tag "$one")" != "$(expected_tag "$two")" ] || fail "the two fixture worktrees expect one tag"
  [ "$(image_of "$one" "$ci")" = "$(image_of "$one" "$ci")" ] || fail "CI='$ci': one worktree, two tags"
done

# A symbolic link to a worktree and the worktree's real path are one worktree: one tag, built from the real name.
ln -s "$one" "$fixture/link-to-one"
check_tag "run through a link" "$fixture/link-to-one" unset
[ "$(image_of "$fixture/link-to-one" unset)" = "$(image_of "$one" unset)" ] || fail "a link and its target differ"

# In CI: the stable name, whatever the path.
for repo_dir in "$one" "$two"; do
  got="$(image_of "$repo_dir" true)" || { fail "CI=true run in $repo_dir: $got"; continue; }
  [ "$got" = "apilite-test:local" ] || fail "CI=true: expected apilite-test:local, got $got"
done

# Hostile folder names. The first is cut at 40 bytes long before its non-ASCII letter; the others have capitals,
# spaces, a non-ASCII letter and a quote inside the first 40 bytes, and a name of dots and dashes only.
make_repo "$fixture/c" "Wt $(printf 'A%.0s' $(seq 1 140)) é!"
check_tag "long name" "$made_repo" unset
make_repo "$fixture/d" "Café Wt-ÄÖ's.x_y"
check_tag "non-ASCII name" "$made_repo" unset
make_repo "$fixture/e" "-.-"
check_tag "dots and dashes" "$made_repo" unset

# Two paths whose SHA-256 starts with the same 48 bits (found by the round-2 reviewer) still get two tags.
make_repo "$sha48_root/00321e34" worktree
first_sha48="$made_repo"
make_repo "$sha48_root/00e2b526" worktree
second_sha48="$made_repo"
check_tag "sha48 pair, first" "$first_sha48" unset
check_tag "sha48 pair, second" "$second_sha48" unset
[ "$(image_of "$first_sha48" unset)" != "$(image_of "$second_sha48" unset)" ] || fail "the sha48 pair shares a tag"

[ "$failures" -eq 0 ]
echo "PASS apil21-test-image-tag: per-worktree tag outside CI, apilite-test:local in CI, one tag per run"
