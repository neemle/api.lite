import sys

WALK = "src/Neemle.ApiLite.Runtime/RequiredBody.cs"
EMIT = "src/Neemle.ApiLite.Generator/BodyEmit.cs"
FIND_ALL = "RequestBody.Utf8Text(utf8), shape, new Spelling(ignoreCase, naming), maxDepth, ValidationErrorSink.Cap + 1"

MUTANTS = {
    # AC5: the finding skipped for a byte source, first mode only, at the emitter.
    "find-skipped-first-mode": [
        (EMIT, ": When(Present(), refuse.Message(Cs.Id(Missing)));",
         ": When(Cs.Binary(CsOperator.AndAlso, Cs.Literal(false), Present()), refuse.Message(Cs.Id(Missing)));", 1),
    ],
    # AC5: the byte list stops at the cap, so a longer list is no longer told as truncated.
    "list-cut-at-cap": [(WALK, FIND_ALL, FIND_ALL.replace("Cap + 1", "Cap"), 1)],
    # AC3: the byte finder drops the JSON context's case-insensitive matching.
    "byte-finder-case": [
        (WALK, "RequestBody.Utf8Text(utf8), shape, new Spelling(ignoreCase, naming)",
         "RequestBody.Utf8Text(utf8), shape, new Spelling(false, naming)", 2),
    ],
}

for path, old, new, times in MUTANTS[sys.argv[1]]:
    with open(path, encoding="utf-8") as source:
        text = source.read()
    # FindAll's call is wrapped over lines; compare without the line break it has.
    flat = text.replace("return Search(\n            ", "return Search(")
    if flat.count(old) != times:
        sys.exit(f"mutant {sys.argv[1]}: {path} holds the text {flat.count(old)} times")
    with open(path, "w", encoding="utf-8") as source:
        source.write(flat.replace(old, new))
