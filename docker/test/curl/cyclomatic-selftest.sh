#!/usr/bin/env bash
# The cyclomatic guard of the awk walkers (section 301: a function has at most 10) and the plants of its counter
# cyclomatic.awk. A step of the self-test of stage curl-dev. Each plant is a small awk text whose figure is known; the
# walkers of this folder (every *.awk but the counter) are then measured, and a function over the limit is a failure
# that names it. The figure is 1 + the decision points (if, else if, while, for, ?:); the strict figure also counts
# && and ||, and is shown, not limited.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=docker/test/curl/selftest-lib.sh
source "$here/selftest-lib.sh"
LIMIT=10

# figures <awk text>: "<name> <figure> <strict figure>" per unit of the text.
figures() { printf '%s\n' "$1" | awk -f "$here/cyclomatic.awk"; }

# ifs <n>: a function f with n ifs.
ifs() {
  local k text="function f(x) {"
  for ((k = 0; k < $1; k++)); do text+=$'\n'"  if (x == $k) x++"; done
  printf '%s\n}' "$text"
}

# tabbed <n>: a function f with n ifs, each written with a tab between the keyword and the parenthesis (A09).
tabbed() {
  local k text="function f(x) {"
  for ((k = 0; k < $1; k++)); do text+=$'\n  if\t(x == '"$k"$') x++'; done
  printf '%s\n}' "$text"
}

# limit_check <awk text>: "over: <names>" or "within".
limit_check() {
  local names
  names="$(figures "$1" | awk -v max="$LIMIT" '$2 > max { printf "%s ", $1 }')"
  [ -z "$names" ] && echo within || echo "over: $names"
}

t_counter() {
  local nine ten each
  nine="$(ifs 9)"
  ten="$(ifs 10)"
  verdict 'ten decision points make 11, which is over the limit' "$(limit_check "$ten")" 'over: f'
  verdict 'nine decision points make 10, which is within it' "$(limit_check "$nine")" within
  each=$'function g(x,   i) {\n  if (x) i = 1\n  else if (i) i = 2\n  while (i) i--\n  for (;;) break'
  each+=$'\n  return x ? 1 : 2\n}'
  verdict 'an if, an else if, a while, a for and a ?: each count one' "$(figures "$each")" 'g 6 6'
  verdict 'an if in a comment or in a string is not counted' \
    "$(figures $'function g(x) {\n  # if (x) while (x)\n  return "if (x)" # for (;;)\n}')" 'g 1 1'
  verdict 'a name that ends in if is no decision' "$(figures $'function g(x) {\n  elif(x)\n  xif (x)\n}')" 'g 1 1'
  verdict '&& and || count in the strict figure only' "$(figures $'function g(x) {\n  if (x && x || x) x++\n}')" 'g 2 4'
  verdict 'END is a unit of its own' "$(figures $'function g(x) { return x }\nEND { if (n) print n }')" 'END 2 2'
  verdict 'A09 ten ifs with a tab before the parenthesis make 11, which is over the limit' \
    "$(limit_check "$(tabbed 10)")" 'over: f'
  verdict 'A09 nine ifs with a tab before the parenthesis make 10, which is within it' \
    "$(limit_check "$(tabbed 9)")" within
  each=$'function g(x,   i) {\n  if\t(x) i = 1\n  while\t(i) i--\n  for\t(;;) break\n}'
  verdict 'A09 a tab before the parenthesis of an if, a while and a for counts' "$(figures "$each")" 'g 4 4'
  verdict 'the last function of the text is measured' "$(limit_check "function a() { }"$'\n'"$ten")" 'over: f'
}

# t_walkers: every walker of this folder is within the limit; the largest figure is in the name of the verdict.
t_walkers() {
  local f text
  for f in "$here"/*.awk; do
    [ "${f##*/}" != cyclomatic.awk ] || continue
    text="$(cat "$f")"
    verdict "${f##*/}: no function over $LIMIT (largest: $(figures "$text" | sort -k2 -n | tail -1))" \
      "$(limit_check "$text")" within
  done
}

t_counter
t_walkers
selftest_finish "cyclomatic self-test"
