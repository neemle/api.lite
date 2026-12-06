# Blanks the comments of C# source (docker/test/curl/coverage.sh, the scan of the demo's Map calls): reads the files on
# the command line or standard input and prints their text with every // comment and every /* */ comment removed.
# String and character literals are kept as they are and are skipped as a whole, so a // or a /* inside one does not
# start a comment. This is a small lexer for the code of the repo's own demo, not a C# parser: it knows no raw string
# (""" ... """), no preprocessor directive and no interpolation hole that holds a quote.
{ doc = doc $0 "\n" }
END {
  n = length(doc); i = 1; out = ""
  while (i <= n) {
    two = substr(doc, i, 2)
    c = substr(doc, i, 1)
    if (two == "//") { while (i <= n && substr(doc, i, 1) != "\n") i++ }
    else if (two == "/*") { i = block_end(i); out = out " " }
    else if (c == "\"" || c == "'") i = literal(i)
    else { out = out c; i++ }
  }
  printf "%s", out
}

# block_end(i): the index after the */ that closes the comment starting at i (the end of the text when it never closes).
function block_end(i,   j) {
  j = index(substr(doc, i + 2), "*/")
  return j == 0 ? n + 1 : i + j + 3
}

# literal(i): copies the literal that opens at i to the output, up to its closing quote; returns the index after it.
function literal(i,   q, e) {
  q = substr(doc, i, 1); out = out q; i++
  while (i <= n) {
    e = substr(doc, i, 1); out = out e; i++
    if (e == "\\") { out = out substr(doc, i, 1); i++ }
    else if (e == q) break
  }
  return i
}
