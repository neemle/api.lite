"""Compares base and head and reads the mutant runs. Prints to the job log."""
import collections
import pathlib
import sys
import xml.etree.ElementTree as ET

out = pathlib.Path(sys.argv[1])
NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
PROJECTS = ["UnitTests", "IntegrationTests"]


def results(phase, project):
    path = out / phase / "trx" / (project + ".trx")
    if not path.exists():
        return None
    root = ET.parse(path).getroot()
    classes = {}
    for unit in root.iter(NS + "UnitTest"):
        method = unit.find(NS + "TestMethod")
        classes[unit.get("id")] = method.get("className").split(",")[0].split(".")[-1].split("+")[0]
    return [(classes.get(r.get("testId"), "?"), r.get("testName"), r.get("outcome"))
            for r in root.iter(NS + "UnitTestResult")]


print("=== AC3 test names, base against head")
for project in PROJECTS:
    base, head = results("base", project), results("head", project)
    if base is None or head is None:
        print(project, "MISSING trx", base is None, head is None)
        continue
    for label, rows in (("base", base), ("head", head)):
        print(project, label, "results", len(rows), dict(collections.Counter(r[2] for r in rows)))
    b = collections.Counter((c, n) for c, n, _ in base)
    h = collections.Counter((c, n) for c, n, _ in head)
    print(project, "only in base:", sum((b - h).values()), "only in head:", sum((h - b).values()))
    for key, times in sorted((b - h).items())[:40]:
        print("   - ", times, key[0], key[1][:200])
    for key, times in sorted((h - b).items())[:40]:
        print("   + ", times, key[0], key[1][:200])

print("=== fixtures compiled, (class, token hash), base against head")
base = {p.name for p in (out / "base" / "fx").glob("*")}
head = {p.name for p in (out / "head" / "fx").glob("*")}
print("base", len(base), "head", len(head), "only base", len(base - head), "only head", len(head - base))
by_hash_base = {n.split("__")[1] for n in base}
by_hash_head = {n.split("__")[1] for n in head}
print("by content alone: only base", len(by_hash_base - by_hash_head), "only head", len(by_hash_head - by_hash_base))
differing = out / "differing"
differing.mkdir(exist_ok=True)
for label, names, others, phase in (("base", base, by_hash_head, "base"), ("head", head, by_hash_base, "head")):
    lost = sorted(n for n in names if n.split("__")[1] not in others)
    print("content only in", label, ":", len(lost), dict(collections.Counter(n.split("__")[0] for n in lost)))
    for name in lost:
        (differing / (label + "__" + name)).write_bytes((out / phase / "fx" / name).read_bytes())

print("=== does the generated output of the splice fixtures compile")
for phase in ("base", "head"):
    total, bad = collections.Counter(), collections.Counter()
    sample = {}
    for path in (out / phase / "out").glob("*"):
        cls = path.name.split("__")[0]
        lines = path.read_text().split("\n")
        total[cls] += 1
        if lines[0] != "0":
            bad[cls] += 1
            sample.setdefault(cls, lines[1:3])
    print(phase, "fixtures", sum(total.values()), "with compile errors", sum(bad.values()))
    for cls in sorted(total):
        print("   ", phase, cls, "compiled", total[cls], "with errors", bad[cls],
              (sample.get(cls, [""])[0])[:160] if cls in sample else "")

print("=== helpers 23..25, base against head")
a, b = (out / "base" / "helpers.txt").read_text().splitlines(), (out / "head" / "helpers.txt").read_text().splitlines()
print("lines", len(a), len(b), "identical" if a == b else "DIFFERENT")
for line in b:
    print("   ", line)
if a != b:
    for x, y in zip(a, b):
        if x != y:
            print("base:", x, "\nhead:", y)

splice = set((out / "splice.txt").read_text().strip().split(","))
for phase in ("syntax", "semantic"):
    print("=== mutant", phase, ": every spliced fragment no longer compiles; tests of the splice classes")
    for project in PROJECTS:
        rows = results(phase, project)
        if rows is None:
            print(project, "MISSING trx")
            continue
        per = collections.defaultdict(lambda: collections.defaultdict(list))
        for cls, name, outcome in rows:
            if cls in splice:
                per[cls][outcome].append(name)
        for cls in sorted(per):
            passed, failed = per[cls]["Passed"], per[cls]["Failed"]
            print(project, phase, cls, "passed", len(passed), "failed", len(failed))
            if cls == "McpRequiredAliasGroupTests":
                for name in passed:
                    print("      PASSED", name[:200])
                for name in failed:
                    print("      FAILED", name[:200])
        outside = [(c, n) for c, n, o in rows if o == "Failed" and c not in splice]
        print(project, phase, "failed outside the splice classes:", len(outside))
        for c, n in outside[:10]:
            print("      ", c, n[:160])
