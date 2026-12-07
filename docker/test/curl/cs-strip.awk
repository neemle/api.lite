# The lexer of the scan of the demo's Map calls (docker/test/curl/coverage.sh): it reads ONE C# file and prints its code
# with every // and /* */ comment removed and the text of every string made inert, so that what is left can be searched
# for calls. In string text the characters ( ) , < > are written _ and the word Map is written M_p, so a string can
# neither spell a call nor hide one. It knows the forms of C# strings the demo uses: "..." with escapes, verbatim
# @"...", raw """...""" and interpolated $"..." (whose holes are code, with strings of their own), and character
# literals.
# What it does not know, it refuses: a line "@@UNMODELLED@@ <file>: line <n>: <reason>" is printed and the scan stops.
# Refused: an interpolated raw string, an interpolated verbatim string, a preprocessor directive (#if hides code from
# the compiler, and from nobody else), a unicode escape in code (C# reads \u004dapGet as MapGet; strings, character
# literals and comments keep theirs), a comment, string, character literal or hole that is not closed. The scan is
# a guard for the repo's own small demo, so refusing a form costs nothing; counting or skipping one would hide a route.
{ doc = doc $0 "\n" }
END { n = length(doc); i = 1; out = ""; code(0); printf "%s\n", out }

# refuse(why): names the refusal and ends the scan of this file.
function refuse(why,   head) {
  head = substr(doc, 1, i); gsub(/[^\n]/, "", head)
  printf "@@UNMODELLED@@ %s: line %d: %s\n", FILENAME, length(head) + 1, why
  i = n + 1; dead = 1
}

# lit(s): a piece of a string, made inert, to the output.
function lit(s) { gsub(/[(),<>]/, "_", s); gsub(/Map/, "M_p", s); out = out s }

# code(hole): code from i on, one construct at a time; in a hole it ends at the } that closes it (i is left on it).
# level counts the holes that are open, depth[level] the { that were opened inside the hole of that level.
function code(hole,   lv, done) {
  lv = ++level; depth[lv] = 0
  while (i <= n && !done) done = step(hole, lv)
  level--
  if (hole && !done && !dead) refuse("an interpolation hole that is not closed")
}

# step(hole, lv): the construct at i (a comment, a literal, a directive or one character of code); 1 when it is the }
# that closes the hole.
function step(hole, lv,   c, two, pfx) {
  c = substr(doc, i, 1); two = substr(doc, i, 2); pfx = prefix()
  if (two == "//") line_comment()
  else if (two == "/*") block()
  else if (c == "'") char_lit()
  else if (pfx != "-") string_lit(pfx)
  else if (c == "#" && line_start()) refuse("a preprocessor directive")
  else if (c == "\\") refuse("a unicode escape in code, which can spell a name")
  else if (hole && c == "}" && depth[lv] == 0) return 1
  else plain(c, hole, lv)
  return 0
}

# plain(c, hole, lv): one character of code, to the output; in a hole the { and } are counted.
function plain(c, hole, lv) {
  if (hole && c == "{") depth[lv]++
  if (hole && c == "}") depth[lv]--
  out = out c; i++
}

function line_comment() { while (i <= n && substr(doc, i, 1) != "\n") i++ }

# prefix(): the $ and @ in front of a string that opens at i ("" for a plain one), "-" when no string opens here.
function prefix(   p) {
  for (p = i; p < i + 3 && substr(doc, p, 1) ~ /[$@]/; p++);
  return substr(doc, p, 1) == "\"" ? substr(doc, i, p - i) : "-"
}

function line_start(   j) {
  for (j = i - 1; j >= 1 && substr(doc, j, 1) ~ /[ \t]/; j--);
  return j < 1 || substr(doc, j, 1) == "\n"
}

function block(   j) {
  j = index(substr(doc, i + 2), "*/")
  if (j == 0) refuse("a block comment that is not closed")
  else { i += j + 3; out = out " " }
}

function char_lit(   s, e) {
  s = "'"; i++
  while (i <= n) {
    e = substr(doc, i, 1)
    if (e == "\\") { s = s substr(doc, i, 2); i += 2; continue }
    s = s e; i++
    if (e == "'") { out = out s; return }
    if (e == "\n") break
  }
  refuse("a character literal that is not closed")
}

# string_lit(prefix): the string that opens at i, by its prefix and the length of its run of opening quotes.
function string_lit(pfx,   q) {
  for (q = 0; substr(doc, i + length(pfx) + q, 1) == "\""; q++);
  if (q >= 3 && pfx == "") raw_str(q)
  else if (q >= 3) refuse("an interpolated raw string")
  else if (pfx == "") quoted("")
  else if (pfx == "@") verbatim()
  else if (pfx == "$") quoted("$")
  else refuse("an interpolated verbatim string, or a prefix the scan does not model: " pfx)
}

# quoted(pfx): "..." or $"..." (pfx "$"): escapes are skipped; in $"..." a { opens a hole of code, {{ and }} are text.
function quoted(pfx,   s, e, two) {
  s = pfx "\""; i += length(pfx) + 1
  while (i <= n) {
    e = substr(doc, i, 1)
    if (e == "\\") { s = s substr(doc, i, 2); i += 2; continue }
    two = substr(doc, i, 2)
    if (pfx == "$" && (two == "{{" || two == "}}")) { s = s two; i += 2; continue }
    if (pfx == "$" && e == "{") { lit(s "{"); s = ""; i++; code(1); if (i > n) return; out = out "}"; i++; continue }
    s = s e; i++
    if (e == "\"") { lit(s); return }
    if (e == "\n") break
  }
  refuse("a string that is not closed on its line")
}

function verbatim(   s, e) {
  s = "@\""; i += 2
  while (i <= n) {
    e = substr(doc, i, 1); s = s e; i++
    if (e != "\"") continue
    if (substr(doc, i, 1) == "\"") { s = s "\""; i++ } else { lit(s); return }
  }
  refuse("a verbatim string that is not closed")
}

# raw_str(q): """...""" with q quotes (q >= 3) ends at the next run of q quotes.
function raw_str(q,   d, k, j) {
  for (k = 0; k < q; k++) d = d "\""
  j = index(substr(doc, i + q), d)
  if (j == 0) { refuse("a raw string that is not closed"); return }
  lit(substr(doc, i, j + 2 * q - 1)); i += j + 2 * q - 1
}
