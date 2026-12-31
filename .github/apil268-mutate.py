"""APIL-268 AC6: applies one named mutant to the checkout. Never merged."""
import sys

SHAPE = "src/Neemle.ApiLite.Generator/WireShape.cs"
FACTS = "src/Neemle.ApiLite.Generator/WireShapeFacts.cs"

MUTANTS = {
    "element-nullability-lost": [
        (SHAPE, "Element: Of(item, null, path + \"[]\", depth + 1))",
         "Element: Of(item, null, path + \"[]\", depth + 1) with { Nullable = false })"),
        (SHAPE, "Element: Of(entries.TypeArguments[1], null, path + \"{}\", depth + 1))",
         "Element: Of(entries.TypeArguments[1], null, path + \"{}\", depth + 1) with { Nullable = false })"),
    ],
    "default-read-as-absent": [
        (SHAPE, "Defaulted = required.HasDefault(type, exposed),", "Defaulted = false,"),
    ],
    "rule-kind-dropped": [
        (FACTS, ".SelectMany(Stated)];", ".SelectMany(Stated).Where(rule => rule.Keyword != \"pattern\")];"),
    ],
    "enum-wire-name-is-the-csharp-name": [
        (FACTS, "new WireShape.EnumMember(field.Name, name, value)", "new WireShape.EnumMember(field.Name, field.Name, value)"),
        (FACTS, "out var name)) written.Add(value, name = JsonName(field));", "out _)) written.Add(value, JsonName(field));"),
    ],
    "override-read-at-its-root": [
        (SHAPE, "var exposed = written ? WireShapeFacts.Exposed(type, member) : member;", "var exposed = member;"),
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
