# Provenance: APIL-21 FULL round 2. Sourced by the apil21 shell tests (it is not a test and run.sh never starts it).
# A function stands in for docker and records every call of one run.sh into $APIL21_RECORD, tab-separated:
#   info
#   compose<TAB><APILITE_TEST_IMAGE><TAB><the arguments after "compose -f <file>">
#   run<TAB><the image of a docker run><TAB><the script it runs>
# The caller sets $repo (this repository) and $fixture (its own temporary folder) before it sources this file.
# shellcheck shell=bash disable=SC2154,SC2034
export APIL21_RECORD="$fixture/record"

docker() {
  case "$1" in
    info)
      printf 'info\n' >> "$APIL21_RECORD"
      printf '["name=seccomp,profile=builtin"]\n'
      ;;
    compose)
      shift 3
      printf 'compose\t%s\t%s\n' "$APILITE_TEST_IMAGE" "$*" >> "$APIL21_RECORD"
      ;;
    run)
      local previous="" arg seen=""
      for arg in "$@"; do
        if [ "$seen" = bash ]; then
          printf 'run\t%s\t%s\n' "$previous" "$arg" >> "$APIL21_RECORD"
          break
        fi
        if [ "$arg" = bash ]; then seen=bash; else previous="$arg"; fi
      done
      ;;
  esac
  return 0
}
export -f docker

# make_repo <parent> <name>: the two scripts run.sh needs, copied to <parent>/<name>, which is left in $made_repo (not
# printed: a command substitution would drop a newline that ends the name).
make_repo() {
  mkdir -p "$1/$2/docker/test"
  cp "$repo/docker/test/run.sh" "$repo/docker/test/output-dirs.sh" "$1/$2/docker/test/"
  made_repo="$1/$2"
}

# run_sh <repo> <ci> <stage>: runs run.sh there with CI as given (the word unset leaves it out), after emptying the
# record; the log of the run is $fixture/run.log. Returns run.sh's exit status.
run_sh() {
  : > "$APIL21_RECORD"
  local ci_args=("CI=$2") status=0
  if [ "$2" = unset ]; then ci_args=(-u CI); fi
  env "${ci_args[@]}" bash "$1/docker/test/run.sh" "$3" > "$fixture/run.log" 2>&1 || status=$?
  return "$status"
}

# expected_tag <repo>: the tag run.sh must give outside CI, computed here in another way: the first 32 hex digits of
# the SHA-256 of the physical path, a dash, the folder name with every byte outside [A-Za-z0-9._-] turned into a dash,
# lower-cased, cut to 40 bytes.
expected_tag() {
  local physical digest name
  physical="$(cd "$1" && pwd -P)"
  digest="$(printf '%s' "$physical" | sha256sum | cut -d ' ' -f 1 | cut -c 1-32)"
  name="$(printf '%s' "${physical##*/}" | LC_ALL=C sed 's/[^A-Za-z0-9._-]/-/g' | tr 'A-Z' 'a-z' | head -c 40)"
  printf 'apilite-test:%s-%s\n' "$digest" "$name"
}
