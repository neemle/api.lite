import sys

WALK = "src/Neemle.ApiLite.Runtime/RequiredBody.cs"
FIND_ALL = "RequestBody.Utf8Text(utf8), shape, new Spelling(ignoreCase, naming), maxDepth, ValidationErrorSink.Cap + 1"

MUTANTS = {
    # AC5: the required-member finding skipped for a byte source.
    "find-skipped": [
        (WALK,
         "return First(Search(RequestBody.Utf8Text(utf8), shape, new Spelling(ignoreCase, naming), maxDepth, 1));",
         "return null;"),
        (WALK, "return Search(\n            " + FIND_ALL + ");", "return [];"),
    ],
    # AC5: list mode cut to the first error, the rules: a byte source takes the first-error validator.
    "list-first-rule": [
        ("src/Neemle.ApiLite.Generator/BodyEmit.cs",
         "in Rules(body, value, source.Refuse)) yield return statement;",
         "in Rules(body with { ListErrors = body.ListErrors && source.Request }, value, source.Refuse))\n"
         "            yield return statement;"),
    ],
    # AC5: list mode cut to the first error, the missing members.
    "list-first-member": [
        (WALK, FIND_ALL + ");", FIND_ALL.replace("ValidationErrorSink.Cap + 1", "1") + ");"),
    ],
}

for path, old, new in MUTANTS[sys.argv[1]]:
    with open(path, encoding="utf-8") as source:
        text = source.read()
    if text.count(old) != 1:
        sys.exit(f"mutant {sys.argv[1]}: {path} holds the text {text.count(old)} times")
    with open(path, "w", encoding="utf-8") as source:
        source.write(text.replace(old, new))
