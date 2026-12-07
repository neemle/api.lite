#!/usr/bin/env bash
# The life of a case and the journals of the subshells (docs/testing.md, "The curl suite"). Sourced by lib.sh, which
# keeps the harness and its variables; this file holds the functions that decide what a failure, a run error and a
# state of the case mean. It runs nothing by itself.
#
# The state of the case (idle, open, closed) is a file of the scratch folder ($WORK/case-state), so that a subshell sees
# and changes the same state as the shell that runs the case. What a subshell records goes to two journals of the same
# folder, because its variables are lost with it: failures ($WORK/subshell-fails) and run errors
# ($WORK/subshell-errors). A journal has one line a record (a newline in a text is written as \n, so a record is
# counted once), and is read once: what the main shell took from it is removed. A journal that cannot be read is a run
# error and keeps what it holds.

# fail <text>: records a failure of the case. In a subshell it goes to the journal that begin, finish and run_cases read
# (if the journal cannot be written the whole run is ended, so a failure is never lost). After finish it is a run error,
# not a failure: the verdict is written.
fail() {
  if in_subshell; then
    journal subshell-fails "$*"
    return 0
  fi
  after_finish "a failure ($*)" || return 0
  CASE_FAILS+=("$*")
}

# run_error <text>: printed and counted. In a subshell the count would be lost, and a $(...) swallows the text, so the
# error also goes to the journal that collect_subshell_errors prints and counts.
run_error() {
  echo "RUN-ERROR $*"
  if in_subshell; then
    journal subshell-errors "$*"
    return 0
  fi
  RUN_ERRORS=$((RUN_ERRORS + 1))
}

# after_finish <what>: the case is closed, so what it does now is lost: a run error naming it, and status 1.
after_finish() {
  ! case_is closed || { run_error "$1 after finish() of ${CASE_FN:-a case}: lost, the verdict is written"; return 1; }
}

# case_is <state>: the state of the case (idle, open or closed) is that. A state file that is missing, cannot be read or
# holds anything else is a run error (the run cannot be trusted) and no state.
case_is() {
  local state
  { IFS= read -r state < "$WORK/case-state"; } 2> /dev/null || state=""
  case "$state" in
    idle | open | closed) [ "$state" = "$1" ] ;;
    *)
      run_error "the state of the case cannot be read ($WORK/case-state holds '$state')"
      return 1
      ;;
  esac
}

set_case_state() {
  printf '%s\n' "$1" > "$WORK/case-state" || run_error "cannot write the state of the case"
}

# in_subshell: true in a subshell of the shell that runs the suite (init_suite noted it).
in_subshell() { [ -n "$WORK" ] && [ "$BASHPID" != "$MAIN_PID" ]; }

# main_only <function>: begin and finish keep the data of the case in variables; in a subshell it would be lost.
main_only() {
  ! in_subshell || run_error "$1() in a subshell: the data of the case is not shared with the shell that runs it"
}

# journal <name> <text>: appends one line to that journal of the scratch folder.
journal() { printf '%s\n' "${2//$'\n'/\\n}" >> "$WORK/$1" || kill -TERM "$MAIN_PID"; }

# journal_take <name>: the records of that journal go to JOURNAL and are removed from it. A journal that cannot be read
# is a run error (status 1) and is left as it is; one that cannot be written to empty it is a run error too.
journal_take() {
  JOURNAL=()
  { mapfile -t JOURNAL < "$WORK/$1"; } 2> /dev/null || {
    run_error "cannot read the journal $1 of the scratch folder: what it holds is not counted"
    return 1
  }
  : > "$WORK/$1" || run_error "cannot write the journal $1 of the scratch folder: it cannot be emptied"
}

# collect_subshell_fails: the failures a subshell recorded are failures of the case (before its begin: of the next). A
# journal that has gone missing is a failure of the case too.
collect_subshell_fails() {
  local line
  if [ ! -e "$WORK/subshell-fails" ]; then
    CASE_FAILS+=("the journal of failures in a subshell is missing")
    return 0
  fi
  journal_take subshell-fails || return 0
  for line in "${JOURNAL[@]}"; do CASE_FAILS+=("(in a subshell) $line"); done
}

# collect_late_fails <case function>: a subshell recorded a failure that no finish took: each is a run error.
collect_late_fails() {
  local line
  journal_take subshell-fails || return 0
  for line in "${JOURNAL[@]}"; do run_error "$1 recorded a failure in a subshell after finish(): lost: $line"; done
}

# collect_subshell_errors: the run errors of subshells are printed and counted by the main shell.
collect_subshell_errors() {
  local line
  in_subshell && return 0
  journal_take subshell-errors || return 0
  for line in "${JOURNAL[@]}"; do
    echo "RUN-ERROR (counted from a subshell) $line"
    RUN_ERRORS=$((RUN_ERRORS + 1))
  done
}
