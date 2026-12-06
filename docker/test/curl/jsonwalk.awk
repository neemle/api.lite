# A small JSON walk for the coverage check and the cases (docker/test/curl): reads a JSON document on standard input
# and prints what a text search cannot find reliably, whatever the whitespace, key order or escaping of the document.
#   awk -v mode=operations -f jsonwalk.awk   "METHOD /path" of every operation under paths.<path>.<method>
#   awk -v mode=secured -f jsonwalk.awk      the same, for the operations that carry a "security" member
#   awk -v mode=tools -f jsonwalk.awk        the "name" of every entry of result.tools
# It tokenises strings (with escapes), tracks the depth of braces and brackets, and treats a string followed by a colon
# (blanks allowed) as a key. A key at depth d is remembered as key[d]. It does not validate the document.
{ doc = doc $0 "\n" }
END {
  n = length(doc); depth = 0; instr = 0; buf = ""; want = 0
  for (i = 1; i <= n; i++) {
    c = substr(doc, i, 1)
    if (instr) {
      if (c == "\\") {
        e = substr(doc, i + 1, 1)
        buf = buf (e == "/" ? "/" : "\\" e)
        i++
      } else if (c != "\"") {
        buf = buf c
      } else {
        instr = 0
        j = i + 1
        while (substr(doc, j, 1) ~ /[ \t\r\n]/) j++
        if (substr(doc, j, 1) == ":") key_seen(buf)
        else if (want) { print buf; want = 0 }
      }
      continue
    }
    if (c == "\"") { instr = 1; buf = "" }
    else if (c == "{" || c == "[") depth++
    else if (c == "}" || c == "]") depth--
  }
}

function key_seen(k) {
  key[depth] = k
  if (mode == "tools" && depth == 4 && k == "name" && key[1] == "result" && key[2] == "tools") want = 1
  if (key[1] != "paths") return
  if (depth == 3 && mode == "operations" && k ~ /^(get|put|post|delete|patch|head|options|trace)$/)
    print toupper(k), key[2]
  if (depth == 4 && k == "security" && mode == "secured") print toupper(key[3]), key[2]
}
