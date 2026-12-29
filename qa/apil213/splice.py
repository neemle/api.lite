"""Names the test classes that compile a fixture with a shared fragment, and breaks the fragments."""
import pathlib
import re
import sys

tree = pathlib.Path(sys.argv[1])
tests = tree / "tests"
mode = sys.argv[2]

if mode == "classes":
    found = set()
    for path in tests.rglob("*.cs"):
        if path.name == "McpHostSource.cs" or {"bin", "obj"} & set(path.parts):
            continue
        source = path.read_text(encoding="utf-8-sig")
        if re.search(r"McpHostSource\.|McpToolFixture\.|ValidationNestedCollectionFixture\b", source):
            found.update(re.findall(r"\bclass\s+(\w+Tests)\b", source))
    print(",".join(sorted(found)))
    sys.exit(0)

fragments = tests / "Neemle.ApiLite.TestSupport/McpHostSource.cs"
source = fragments.read_text(encoding="utf-8-sig")
count = 0


def broken(match):
    global count
    count += 1
    if mode == "syntax":
        # What a splice with the wrong number of quotes leaves behind: C# that is no member.
        line = '        qa-broken " + McpHostSource.X + " ;\n'
    else:
        line = "        private QaUndefinedType? __qa%d;\n" % count
    return match.group(1) + line


source = re.sub(r'(= """\n\n)', broken, source)
assert count >= 15, count
fragments.write_text(source)
print(mode, "fragments broken:", count)
