# Flattens one JSON document read on standard input into "path<TAB>value" lines, one per scalar and one per empty
# container (value {} or []). The path is the keys and array indexes from the top joined by dots
# ("runs.0.results.3.ruleId"); a dot inside a key is written %2E. Strings keep their escapes as written (a raw
# control character in a string is refused, so a value never breaks a line). The reader is strict about what it needs
# and nothing more: it refuses a document that is not one JSON value followed by blanks, a string with a control
# character, a missing comma or colon, and nesting deeper than 100, with one line "!MALFORMED <reason>" and no other
# output. It is the one reader of the gates of docker/test/security (SARIF, the ZAP report), so no gate searches JSON
# text with a pattern.
# Run it with LC_ALL=C: the document is walked byte by byte.
BEGIN { RS = "\001" }
{ doc = doc (NR > 1 ? "\001" : "") $0 }
END {
  n = length(doc); p = 1; depth = 0; nout = 0; err = ""
  value("")
  ws()
  if (err == "" && p <= n) bad("text after the end of the document")
  if (err != "") { print "!MALFORMED " err; exit }
  for (i = 1; i <= nout; i++) print out[i]
}

function bad(why) { if (err == "") err = why; p = n + 2 }
function ch() { return substr(doc, p, 1) }
function ws() { while (p <= n && (ch() == " " || ch() == "\t" || ch() == "\n" || ch() == "\r")) p++ }
function emit(path, v) { out[++nout] = path "\t" v }
function join(path, key) { return path == "" ? key : path "." key }

# value(path): the value at p, flattened under path.
function value(path) {
  ws()
  if (++depth > 100) bad("nested more than 100 levels")
  else if (ch() == "{") object(path)
  else if (ch() == "[") array(path)
  else if (ch() == "\"") emit(path, str())
  else literal(path)
  depth--
}

function literal(path,   t) {
  t = substr(doc, p, 200)
  if (match(t, /^(true|false|null)/) || match(t, /^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?/)) {
    emit(path, substr(t, 1, RLENGTH)); p += RLENGTH
  } else bad("not a JSON value at offset " p)
}

# str(): the string at p (on its opening quote), p moved past the closing quote.
function str(   s, c) {
  p++; s = ""
  while (p <= n && err == "") {
    c = ch()
    if (c == "\"") { p++; return s }
    if (c == "\\") { s = s c substr(doc, p + 1, 1); p += 2; continue }
    if (c < " ") { bad("control character in a string"); return s }
    s = s c; p++
  }
  bad("unterminated string")
  return s
}

# sep(closer): after a member or an element, a comma (more follow, 1) or the closing bracket (done, 0).
function sep(closer,   c) {
  ws(); c = ch()
  if (c == ",") { p++; return 1 }
  if (c == closer) { p++; return 0 }
  bad("expected , or " closer " at offset " p)
  return 0
}

function object(path,   key, more) {
  p++; ws()
  if (ch() == "}") { p++; emit(path, "{}"); return }
  more = 1
  while (more && err == "") {
    ws()
    if (ch() != "\"") { bad("a key was expected at offset " p); return }
    key = str(); gsub(/\./, "%2E", key); ws()
    if (ch() != ":") { bad("a colon was expected at offset " p); return }
    p++
    value(join(path, key))
    more = sep("}")
  }
}

function array(path,   i, more) {
  p++; ws()
  if (ch() == "]") { p++; emit(path, "[]"); return }
  i = 0; more = 1
  while (more && err == "") {
    value(join(path, i++))
    more = sep("]")
  }
}
