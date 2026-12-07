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
# never by depth alone. A key is compared as a JSON reader that decodes it reads it: an escape that spells one printable
# ASCII character (\u0069 for i, \" and \\) is decoded in a key, so "\u0069d" is the key id; any other escape in a key
# is kept as written (a key beyond ASCII is never one of the members this reader looks for). The text of a VALUE keeps
# its escapes. In mode tools every entry of result.tools must be an object with a name; in mode count the top-level
# items member may be given once only, whatever its value.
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
  if (substr(doc, p, 1) == "}") { p++; close_object(); return }
  while (err == "") {
    ws()
    if (substr(doc, p, 1) != "\"") { bad("an object member does not start with a string key"); return }
    k = decoded(str()); ws()
    if (substr(doc, p, 1) != ":") { bad("no colon after the key " k); return }
    p++; key[depth] = k
    value(); member(k, depth, VT, VS); ws()
    c = substr(doc, p, 1)
    if (c == ",") { p++; continue }
    if (c == "}") { p++; close_object(); return }
    bad("expected a comma or } at offset " p); return
  }
}

# close_object(): the object at depth ends. In mode tools an entry of result.tools has had a name by now.
function close_object() {
  if (mode == "tools" && in_tools(depth)) {
    if (!named) bad("an entry of result.tools has no name")
    named = 0
  }
  depth--; VT = "O"
}

# in_tools(d): the object at depth d is an entry of the array result.tools.
function in_tools(d) { return d == 4 && key[1] == "result" && key[2] == "tools" && shape("0010") }

function array(   c, cnt) {
  depth++; isarr[depth] = 1; p++; ws(); cnt = 0
  if (substr(doc, p, 1) == "]") { p++; end_array(0); return }
  while (err == "") {
    value(); cnt++; element(); ws()
    c = substr(doc, p, 1)
    if (c == ",") { p++; continue }
    if (c == "]") { p++; end_array(cnt); return }
    bad("expected a comma or ] at offset " p); return
  }
}

# element(): the value just read is an element of the array at depth. In mode tools an entry of result.tools is an
# object.
function element() {
  if (mode == "tools" && depth == 3 && key[1] == "result" && key[2] == "tools" && shape("001") && VT != "O")
    bad("an entry of result.tools is no object")
}

function end_array(cnt) {
  if (mode == "count" && depth == 2 && key[1] == "items") ncount = cnt
  depth--; VT = "A"
}

# decoded(k): the key as a reader that decodes it reads it (see the head of this file); every other escape stays text.
function decoded(k,   r, e) {
  r = ""
  while (match(k, /\\(u00[2-7][0-9a-fA-F]|["\\])/)) {
    e = substr(k, RSTART + 1, RLENGTH - 1)
    r = r substr(k, 1, RSTART - 1) (length(e) == 1 ? e : sprintf("%c", hex(substr(e, 4))))
    k = substr(k, RSTART + RLENGTH)
  }
  return r k
}

# hex(h): the value of two hexadecimal digits.
function hex(h,   digits) {
  digits = "0123456789abcdef"
  return (index(digits, tolower(substr(h, 1, 1))) - 1) * 16 + index(digits, tolower(substr(h, 2, 1))) - 1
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
  if (mode == "count") return count_member(k, d)
  if (mode == "tools" && d == 4 && k == "name" && key[1] == "result" && key[2] == "tools" && shape("0010")) {
    named = 1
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

# count_member(k, d): mode count reads nothing but the top-level items member, which may be given once.
function count_member(k, d) {
  if (d == 1 && k == "items" && ++items_seen > 1) bad("the top-level items is given twice")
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
