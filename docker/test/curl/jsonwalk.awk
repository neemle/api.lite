# A strict JSON reader for the coverage check and the cases (docker/test/curl). It reads one JSON document on standard
# input, refuses anything that is not a well-formed object, and prints what a text search cannot find reliably, whatever
# the whitespace, key order or escaping of the document.
#   awk -v mode=operations -f jsonwalk.awk   "METHOD /path" of every operation under paths.<path>.<method>
#   awk -v mode=secured -f jsonwalk.awk      the same, for the operations whose "security" array holds a "bearer" member
#   awk -v mode=tools -f jsonwalk.awk        the "name" string of every entry of result.tools
#   awk -v mode=top -f jsonwalk.awk          the members of the top-level object and of its "result" and "error"
#                                            objects, "member<TAB>value": S:text (a string, escapes kept), L:literal
#                                            (number, true, false, null), O (an object) or A (an array); the member
#                                            of a member of result is called "result.isError"
#   awk -v mode=count -f jsonwalk.awk        the number of elements of the top-level "items" array
# The document must be one JSON object, followed by nothing but blanks. The reader checks strings (escapes, no
# control character below U+0020), numbers, literals, commas, colons and brackets. What it does not read it refuses:
# one line, "!MALFORMED <reason>", and nothing else; every consumer must refuse that line. It refuses a duplicate key
# or a key with a dot among the members it reports in mode top (so no key can spell another member's path), a key
# under "paths" that is not a path (no leading /), a number of 200 characters or more, and nesting deeper than 100.
# Operations, security requirements and tools are found by the kind of every container on the way (object or array),
# never by depth alone. It does not decode \u escapes (the demo writes its JSON with System.Text.Json, which writes
# no key that needs one).
{ doc = doc $0 "\n" }
END {
  n = length(doc); p = 1; depth = 0; nout = 0; err = ""; ncount = ""
  ws()
  if (substr(doc, p, 1) != "{") bad("the document is not a JSON object")
  else { value(); ws(); if (err == "" && p <= n) bad("text after the end of the document") }
  if (err != "") { print "!MALFORMED " err; exit }
  if (mode == "count") print ncount
  for (i = 1; i <= nout; i++) print out[i]
}

function bad(why) { if (err == "") err = why; p = n + 2 }
function emit(s) { out[++nout] = s }
function ws() { while (p <= n && substr(doc, p, 1) ~ /[ \t\r\n]/) p++ }

# value(): reads the value at p; VT is its type (O, A, S, L) and VS its text (S and L).
function value(   c) {
  ws(); c = substr(doc, p, 1)
  if (depth > 100) bad("nested more than 100 levels")
  else if (c == "{") object()
  else if (c == "[") array()
  else if (c == "\"") { VS = str(); VT = "S" }
  else literal()
}

function literal(   t) {
  t = substr(doc, p, 200)
  if (match(t, /^(true|false|null)/) || match(t, /^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?/)) {
    if (RLENGTH >= 200) { bad("a number of 200 characters or more"); return }
    VS = substr(t, 1, RLENGTH); VT = "L"; p += RLENGTH
  } else bad("not a JSON value at offset " p)
}

# str(): the string at p (on its opening quote); escapes are checked, \/ is read as /.
function str(   s, c, e) {
  p++; s = ""
  while (p <= n) {
    c = substr(doc, p, 1)
    if (c == "\"") { p++; return s }
    if (c < " ") { bad("a control character in a string"); return "" }
    if (c != "\\") { s = s c; p++; continue }
    e = substr(doc, p + 1, 1)
    if (e == "u" && substr(doc, p + 2, 4) ~ /^[0-9a-fA-F][0-9a-fA-F][0-9a-fA-F][0-9a-fA-F]$/) {
      s = s substr(doc, p, 6); p += 6
    } else if (e != "" && e != "u" && index("\"\\/bfnrt", e) > 0) {
      s = s (e == "/" ? "/" : c e); p += 2
    } else { bad("a bad escape in a string"); return "" }
  }
  bad("a string is not closed"); return ""
}

function object(   k, c) {
  depth++; isarr[depth] = 0; p++; ws()
  if (substr(doc, p, 1) == "}") { p++; depth--; VT = "O"; return }
  while (err == "") {
    ws()
    if (substr(doc, p, 1) != "\"") { bad("an object member does not start with a string key"); return }
    k = str(); ws()
    if (substr(doc, p, 1) != ":") { bad("no colon after the key " k); return }
    p++; key[depth] = k
    value(); member(k, depth, VT, VS); ws()
    c = substr(doc, p, 1)
    if (c == ",") { p++; continue }
    if (c == "}") { p++; depth--; VT = "O"; return }
    bad("expected a comma or } at offset " p); return
  }
}

function array(   c, cnt) {
  depth++; isarr[depth] = 1; p++; ws(); cnt = 0
  if (substr(doc, p, 1) == "]") { p++; end_array(0); return }
  while (err == "") {
    value(); cnt++; ws()
    c = substr(doc, p, 1)
    if (c == ",") { p++; continue }
    if (c == "]") { p++; end_array(cnt); return }
    bad("expected a comma or ] at offset " p); return
  }
}

function end_array(cnt) {
  if (mode == "count" && depth == 2 && key[1] == "items") {
    if (ncount != "") bad("the top-level items is given twice")
    ncount = cnt
  }
  depth--; VT = "A"
}

# shape(bits): the containers at depth 1, 2, ... are of the kinds in bits (0 object, 1 array).
function shape(bits,   i) {
  for (i = 1; i <= length(bits); i++) if (isarr[i] != substr(bits, i, 1)) return 0
  return 1
}

# member(key, depth of the object that holds it, type, text): what each mode reports. key[d] is the key of the member
# being read at depth d and isarr[d] says whether the container at depth d is an array, so a hit needs the exact
# containers on the way: an operation is a member of an object at depth 3 under paths/<path> (objects all the way), a
# bearer requirement is a member of an object inside the array "security" of an operation, a tool name is a member of
# an object inside the array result.tools.
function member(k, d, t, v) {
  if (mode == "top") top_member(k, d, t, v)
  if (mode == "tools" && d == 4 && k == "name" && key[1] == "result" && key[2] == "tools" && shape("0010")) {
    if (t != "S") bad("a tool name is not a string")
    else if (v == "") bad("a tool name is empty")
    else emit(v)
  }
  if (key[1] != "paths") return
  if (d == 2 && k !~ /^\// && shape("00")) bad("a key under paths that is not a path: " k)
  if (mode == "operations" && d == 3 && k ~ /^(get|put|post|delete|patch|head|options|trace)$/ && shape("000"))
    emit(toupper(k) " " key[2])
  if (mode == "secured" && d == 6 && k == "bearer" && key[4] == "security" && shape("000010"))
    emit(toupper(key[3]) " " key[2])
}

function top_member(k, d, t, v,   path) {
  if (t == "S") v = "S:" v
  else if (t == "L") v = "L:" v
  else v = t
  if (d == 1) path = k
  else if (d == 2 && (key[1] == "result" || key[1] == "error") && shape("00")) path = key[1] "." k
  else return
  if (k ~ /[.]/) { bad("a key with a dot: " k); return }
  if (path in seen) { bad("a duplicate key: " path); return }
  seen[path] = 1
  emit(path "\t" v)
}
