# The cyclomatic figure of every function of an awk file (section 301: at most 10), measured the way the file
# cyclomatic-selftest.sh pins. Convention: the figure of a function is 1 + its decision points; a decision point is an
# if (an else if is an if too), a while, a for or a ?: . The second figure also counts every && and || (a stricter
# reading), and is reported, not limited. A unit is a function, an END or BEGIN block, or any other block that starts at
# the first column; comments, strings and regular expressions are not read. Prints "<name> <figure> <strict figure>".
# It is an approximate lexer, not an awk parser: it reads one line at a time, so a decision keyword that follows a
# line break inside one statement, a regular expression it takes for a division and the like can be miscounted; the
# keyword may be followed by spaces or tabs before its parenthesis (a tab must not hide a decision).
function bare(s) {
  gsub(/\\./, "", s); gsub(/"[^"]*"/, "", s); gsub(/\/[^\/ ][^\/]*\//, "", s); sub(/#.*/, "", s)
  return s
}
function count(s, re,   t) { t = s; return gsub(re, "&", t) }
function flush() {
  if (name != "") printf "%s %d %d\n", name, dec + 1, dec + bool + 1
  name = ""; dec = 0; bool = 0
}
/^[^ \t}#]/ {
  flush()
  name = ($1 == "function") ? $2 : (($1 ~ /^(END|BEGIN)/) ? $1 : "rule")
  sub(/\(.*/, "", name)
}
name != "" {
  s = bare($0)
  dec += count(s, "(^|[^A-Za-z_])(if|while|for)[[:space:]]*[(]") + count(s, "[?]")
  bool += count(s, "&&|[|][|]")
}
END { flush() }
