import sys

G = "src/Neemle.ApiLite.Generator/"
MUTANTS = {
    "member-order-compared": [
        (G + "Protocols/ProtocolTypeNames.cs",
         "message.Members.OrderBy(member => member.Name, StringComparer.Ordinal)\n            .Select(",
         "message.Members.Select("),
    ],
    "member-place-dropped": [
        (G + "WireShape.cs", "member.Fact with { Place = order.IndexOf(member.At) }", "member.Fact with { }"),
    ],
    "marker-offered-for-types": [
        (G + "Protocols/ProtocolNameChecks.cs", "owners.Count(owner => owner.Spelled) > 1", "owners.Count < 0"),
    ],
    "control": [],
}

for path, old, new in MUTANTS[sys.argv[1]]:
    text = open(path, encoding="utf-8").read()
    if text.count(old) != 1:
        sys.exit("the text to mutate is not found once in " + path)
    open(path, "w", encoding="utf-8").write(text.replace(old, new))
