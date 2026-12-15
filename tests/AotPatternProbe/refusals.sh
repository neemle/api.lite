#!/usr/bin/env bash
set -euo pipefail
root=$1
tmp=$(mktemp -d "$2/refusals.XXXXXX")
repo="$tmp/repo"
mkdir -p "$repo/tests" "$repo/demo" "$repo/src/inside" "$repo/src/linked" "$tmp/other/tests/AotPatternProbe"
mkdir "$tmp/work-id" "$tmp/work-short-id" "$tmp/cwd" "$tmp/previous" "$tmp/unreadable"
cp -R "$root/tests/AotPatternProbe" "$repo/tests/"
ln -s "$repo/src/linked" "$tmp/link"
touch "$tmp/unreadable/kept"
chmod 0333 "$tmp/unreadable"
publish="$repo/tests/AotPatternProbe/publish.sh"
smoke="$repo/tests/AotPatternProbe/smoke.sh"
export calls="$tmp/calls" REPORT RM_STATUS=0
failures=0

docker() {
  echo "docker $*" >> "$calls"
  case "$1" in
    image) return 0 ;;
    run)
      if [[ " $* " == *" --detach "* ]]; then
        while [[ $1 != --cidfile ]]; do shift; done
        echo probe-id > "$2"
        return 0
      fi
      cat > /dev/null
      printf '%s\n' "$REPORT"
      ;;
    logs) return 0 ;;
    inspect) echo true ;;
    rm) return "$RM_STATUS" ;;
    *) return 1 ;;
  esac
}
tar() {
  echo "tar $*" >> "$calls"
  return 1
}
export -f docker tar

# check <name> <exit status> <text in the output> <call that must not happen> <command...>
check() {
  local name=$1 want=$2 text=$3 forbidden=$4 status=0 out
  shift 4
  : > "$calls"
  out=$("$@" 2>&1) || status=$?
  if [[ $status != "$want" || $out != *"$text"* ]] || { [[ -n $forbidden ]] && grep -q "^$forbidden" "$calls"; }; then
    echo "FAIL $name: exit $status"
    failures=$((failures + 1))
  else
    echo "ok $name"
  fi
}

rows=""
for row in matching default-text custom-text value-of-1000 value-of-1001; do
  rows+="ok [SEC][UC-025] $row: 200"$'\n'
done
complete="${rows}requests.sh: 0 failed"

cd "$tmp/cwd"
check work-inside-src 2 "inside src" tar bash "$publish" "$repo/src/inside" apilite-refusals:x
check work-linked-into-src 2 "inside src" tar bash "$publish" "$tmp/link" apilite-refusals:x
check image-id-as-tag 2 usage "docker image" bash "$publish" "$tmp/work-id" sha256:0123456789ab
check short-id-as-tag 2 usage "docker image" bash "$publish" "$tmp/work-short-id" 0123456789ab
check empty-folder-argument 2 "not a folder" tar bash "$publish" "" apilite-refusals:x
OLDPWD="$tmp/previous" check dash-folder-argument 2 "not a folder" tar bash "$publish" - apilite-refusals:x
check unreadable-folder 2 "Permission denied" tar bash "$publish" "$tmp/unreadable" apilite-refusals:x
REPORT=$complete check complete-run-control 0 "smoke.sh: exit 0" "" bash "$smoke" apilite-refusals:x
REPORT=$complete RM_STATUS=1 check refused-container-removal 1 "cannot remove" "" bash "$smoke" apilite-refusals:x
REPORT=$rows check report-without-summary 1 "did not finish" "" bash "$smoke" apilite-refusals:x
cd "$repo"
CDPATH="$tmp/other:." REPORT=$complete check inherited-cdpath 0 "smoke.sh: exit 0" "" \
  bash tests/AotPatternProbe/smoke.sh apilite-refusals:x
grep() {
  [[ $* != *TypeInitialization* ]] || return 2
  command grep "$@"
}
export -f grep
REPORT=$complete check failed-log-search 1 "smoke.sh: exit 1" "" bash "$smoke" apilite-refusals:x

chmod 0755 "$tmp/unreadable"
echo "refusals.sh: $failures failed"
[[ $failures -eq 0 ]]
