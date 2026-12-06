#!/usr/bin/env bash
# Provenance: APIL-21 FULL round 2, F2, F3 and F4.
# run.sh refuses (exit 2, before any docker call) a repository path with a newline in it, because a command
# substitution drops a newline that ends a folder name and "worktree<newline>" would be taken for its sibling
# "worktree"; and it refuses when the digest of the path cannot be made: the hash command fails, prints nothing or
# prints something that is not a digest. In CI the name is fixed, so a broken hash command does not matter there.
set -euo pipefail

if [ "$EUID" -eq 0 ]; then
  echo "Run this test as a non-root container user." >&2
  exit 2
fi

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fixture="$(mktemp -d)"
trap 'rm -rf "$fixture"' EXIT
# shellcheck source=tests/shell/lib/apil21-fake-docker.bash
source "$repo/tests/shell/lib/apil21-fake-docker.bash"

failures=0
fail() {
  echo "FAIL: $*" >&2
  failures=$((failures + 1))
}

# expect_refused <label> <repo> <word>: run.sh unit outside CI exits 2, says "refused:" and the word, and made no docker
# call at all.
expect_refused() {
  local status=0
  run_sh "$2" unset unit || status=$?
  [ "$status" -eq 2 ] || fail "$1: exit $status, not 2"
  grep -q 'run.sh: refused:.*'"$3" "$fixture/run.log" || fail "$1: no refusal naming '$3': $(cat "$fixture/run.log")"
  [ ! -s "$APIL21_RECORD" ] || fail "$1: docker was called: $(cat "$APIL21_RECORD")"
}

# A folder named "worktree" and its sibling "worktree<newline>": the first runs, the second is refused.
make_repo "$fixture/a" worktree
plain="$made_repo"
make_repo "$fixture/a" $'worktree\n'
expect_refused "folder name ends in a newline" "$made_repo" newline
run_sh "$plain" unset unit || fail "the plain sibling was refused: $(cat "$fixture/run.log")"

# A newline in the middle of the path.
make_repo "$fixture/a"$'\n'b worktree
expect_refused "newline inside the path" "$made_repo" newline

# A link whose target ends in a newline: the link's own name is fine, the physical path is not.
make_repo "$fixture/c" $'target\n'
ln -s "$made_repo" "$fixture/link-to-newline"
expect_refused "link to a folder named with a newline" "$fixture/link-to-newline" newline

# A link whose own name has a newline and whose target is clean: the path the stages mount is the one with the newline.
ln -s "$plain" "$fixture/link"$'\n'name
expect_refused "link named with a newline" "$fixture/link"$'\n'name newline

# The hash command fails (after printing a well-formed digest), prints nothing, prints garbage, prints too few digits.
make_repo "$fixture/d" worktree
hashed="$made_repo"
good="$(printf 'a%.0s' $(seq 1 64))"
export APIL21_HASH_OUT APIL21_HASH_STATUS
sha256sum() { cat > /dev/null; printf '%s  -\n' "$APIL21_HASH_OUT"; return "$APIL21_HASH_STATUS"; }
export -f sha256sum
for variant in "$good:7" ":0" "oops:0" "abcdef:0" "ABCDEF${good:6}:0"; do
  APIL21_HASH_OUT="${variant%:*}"
  APIL21_HASH_STATUS="${variant##*:}"
  expect_refused "hash command '$variant'" "$hashed" digest
done

# In CI the name is fixed and the hash command is never asked.
APIL21_HASH_OUT=oops
APIL21_HASH_STATUS=7
status=0
run_sh "$hashed" true unit || status=$?
[ "$status" -eq 0 ] || fail "CI=true was refused because of the hash command: $(cat "$fixture/run.log")"

# A working hash command is accepted (the stub gives a well-formed digest and succeeds).
APIL21_HASH_OUT="$good"
APIL21_HASH_STATUS=0
run_sh "$hashed" unset unit || fail "a well-formed digest was refused: $(cat "$fixture/run.log")"
grep -q "apilite-test:${good:0:32}-worktree" "$APIL21_RECORD" || fail "the stub digest did not reach the tag"

[ "$failures" -eq 0 ]
echo "PASS apil21-path-refusals: newline paths and an unusable hash command refuse with exit 2 before any docker call"
