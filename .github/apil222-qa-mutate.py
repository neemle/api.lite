"""APIL-222 AC7: applies one named mutant to the checkout. Never merged."""
import sys

SHAPE = "src/Neemle.ApiLite.Generator/WireShape.cs"
MEMBERS = "src/Neemle.ApiLite.Generator/WireMembers.cs"

MUTANTS = {
    "ignored-member-listed": [
        (SHAPE, "rest.Members(type).Select(member => (member, rest.Name(member)));",
         "rest.Members(type).Select(member => (member, (string?)rest.Spelled(member)));"),
        (MEMBERS, "if (ignore == IgnoreKind.Always)", "if (ignore == (IgnoreKind)99)"),
    ],
    "order-by-name": [
        (SHAPE, "foreach (var (member, spelt) in written ? Written(type) : Read(type))",
         "foreach (var (member, spelt) in (written ? Written(type) : Read(type))\n"
         "                .OrderBy(x => x.Name, System.StringComparer.Ordinal))"),
    ],
    "write-side-for-request": [
        (SHAPE, "var read = new Walk(compilation, settings, false, reasons);",
         "var read = new Walk(compilation, settings, true, reasons);"),
    ],
    "cycle-guard-removed": [
        (SHAPE, "if (!found.Contains(id))", "if (found.Count >= 0)"),
    ],
    "list-step-not-counted": [
        (SHAPE, 'Of(item, null, path + "[]", depth + 1)', 'Of(item, null, path + "[]", depth)'),
    ],
    "map-step-not-counted": [
        (SHAPE, 'path + "{}", depth + 1)', 'path + "{}", depth)'),
    ],
}

for path, old, new in MUTANTS[sys.argv[1]]:
    with open(path, encoding="utf-8") as source:
        text = source.read()
    if text.count(old) != 1:
        raise SystemExit(f"{path}: expected exactly one {old!r}, found {text.count(old)}")
    with open(path, "w", encoding="utf-8") as source:
        source.write(text.replace(old, new))
    print(f"mutated {path}")
