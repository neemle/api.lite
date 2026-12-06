#!/usr/bin/env bash
# Provenance: APIL-21, the test image tag of docker/test/run.sh.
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
trap 'rm -rf "$fixture"' EXIT
export APIL21_RECORD="$fixture/record"

docker() {
  case "$1" in
    info) printf '["name=seccomp,profile=builtin"]\n' ;;
    compose) printf 'compose\t%s\t%s\n' "$APILITE_TEST_IMAGE" "$*" >> "$APIL21_RECORD" ;;
    run)
      local previous="" arg
      for arg in "$@"; do
        if [ "$arg" = bash ]; then
          printf 'run\t%s\n' "$previous" >> "$APIL21_RECORD"
          break
        fi
        previous="$arg"
      done
      ;;
  esac
  return 0
}
export -f docker

failures=0
fail() {
  echo "FAIL: $*" >&2
  failures=$((failures + 1))
}

# make_repo <parent> <name>: a copy of the two scripts run.sh needs, at <parent>/<name>.
make_repo() {
  mkdir -p "$1/$2/docker/test"
  cp "$repo/docker/test/run.sh" "$repo/docker/test/output-dirs.sh" "$1/$2/docker/test/"
  echo "$1/$2"
}

# image_of <repo> <ci>: runs the unit stage there with CI as given (the word unset leaves it out) and prints the one
# image every docker call of that run named; fails when the run named none, or more than one.
image_of() {
  : > "$APIL21_RECORD"
  local ci_args=("CI=$2")
  if [ "$2" = unset ]; then ci_args=(-u CI); fi
  env "${ci_args[@]}" bash "$1/docker/test/run.sh" unit > "$fixture/run.log" 2>&1 \
    || { echo "run.sh failed: $(tail -n 3 "$fixture/run.log")" >&2; return 1; }
  grep -q '^compose' "$APIL21_RECORD" || { echo "no compose call recorded" >&2; return 1; }
  grep -q '^run' "$APIL21_RECORD" || { echo "no docker run call recorded" >&2; return 1; }
  # The SDK report is asked for, and before the first shell test starts.
  local sdk_line first_run
  sdk_line="$(grep -n 'stage.sh sdk unit$' "$APIL21_RECORD" | head -n 1 | cut -d: -f1)"
  first_run="$(grep -n '^run' "$APIL21_RECORD" | head -n 1 | cut -d: -f1)"
  if [ -z "$sdk_line" ] || [ "$sdk_line" -gt "$first_run" ]; then
    echo "stage.sh sdk unit was not asked for before the first shell test" >&2
    return 1
  fi
  local distinct
  distinct="$(awk -F '\t' '{print $2}' "$APIL21_RECORD" | sort -u)"
  if [ "$(printf '%s\n' "$distinct" | wc -l)" -ne 1 ]; then
    echo "one run named several images: $(printf '%s ' $distinct)" >&2
    return 1
  fi
  printf '%s\n' "$distinct"
}

one="$(make_repo "$fixture/a" worktree-one)"
two="$(make_repo "$fixture/b" worktree-two)"

# Outside CI: a valid tag of its own per worktree, the same one on a second run, never the shared name.
for ci in unset "" false; do
  first="$(image_of "$one" "$ci")" || { fail "CI='$ci' run in worktree-one"; continue; }
  second="$(image_of "$two" "$ci")" || { fail "CI='$ci' run in worktree-two"; continue; }
  again="$(image_of "$one" "$ci")" || { fail "CI='$ci' second run in worktree-one"; continue; }
  [ "$first" != "$second" ] || fail "CI='$ci': two worktrees share the tag $first"
  [ "$first" = "$again" ] || fail "CI='$ci': one worktree got $first and then $again"
  [ "$first" != "apilite-test:local" ] || fail "CI='$ci': the shared name was used outside CI"
  case "$first" in
    apilite-test:*) ;;
    *) fail "CI='$ci': '$first' is not under apilite-test:" ;;
  esac
done

# A symbolic link to a worktree and the worktree's real path are one worktree: one tag.
ln -s "$one" "$fixture/link-to-one"
via_link="$(image_of "$fixture/link-to-one" unset)" || { fail "run through a link to worktree-one"; via_link=""; }
via_real="$(image_of "$one" unset)" || via_real=""
[ -n "$via_link" ] && [ "$via_link" = "$via_real" ] || fail "link gave '$via_link', real path gave '$via_real'"

# In CI: the stable name, whatever the path.
for repo_dir in "$one" "$two"; do
  got="$(image_of "$repo_dir" true)" || { fail "CI=true run in $repo_dir"; continue; }
  [ "$got" = "apilite-test:local" ] || fail "CI=true: expected apilite-test:local, got $got"
done

# A hostile directory name (capitals, spaces, a non-ASCII letter, 150 characters) still gives a valid tag: only
# lower-case letters, digits, dot, dash and underscore, and the whole reference within Docker's 128-character tag.
long_name="Wt $(printf 'A%.0s' $(seq 1 140)) é!"
hostile="$(make_repo "$fixture/c" "$long_name")"
got="$(image_of "$hostile" unset)" || { fail "hostile path run"; got=""; }
if [ -n "$got" ]; then
  tag="${got#apilite-test:}"
  case "$tag" in
    '' | [!a-z0-9]* | *[!a-z0-9._-]*) fail "the tag '$tag' has a character outside [a-z0-9._-] or starts badly" ;;
  esac
  [ "${#tag}" -le 128 ] || fail "the tag is ${#tag} characters, over Docker's 128"
fi

[ "$failures" -eq 0 ]
echo "PASS apil21-test-image-tag: per-worktree tag outside CI, apilite-test:local in CI, one tag per run"
