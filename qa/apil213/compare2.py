"""Round two: what still passes on a fixture that does not compile. Prints to the job log."""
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


print("=== head as committed")
for project in PROJECTS:
    rows = results("scan", project)
    print(project, None if rows is None else dict(collections.Counter(r[2] for r in rows)))

print("=== head as committed: fixtures with an MCP host whose input does not compile")
total, bad, sample = collections.Counter(), collections.Counter(), {}
for path in (out / "scan" / "in").glob("*"):
    cls = path.name.split("__")[0]
    lines = path.read_text().split("\n")
    total[cls] += 1
    if lines[0] != "0":
        bad[cls] += 1
        sample.setdefault(cls, lines[1:3])
print("fixtures", sum(total.values()), "with input errors", sum(bad.values()), "in", len(bad), "classes of", len(total))
for cls in sorted(bad):
    print("   ", cls, bad[cls], "of", total[cls], "|", " ;; ".join(sample[cls])[:260])

print("=== every member fragment broken: tests that compiled a broken fragment and still passed")
for project in PROJECTS:
    plain, thrown = results("broken", project), results("thrown", project)
    if plain is None or thrown is None:
        print(project, "MISSING trx", plain is None, thrown is None)
        continue
    before = {(c, n): o for c, n, o in plain}
    reached = collections.defaultdict(lambda: collections.Counter())
    survivors = collections.defaultdict(list)
    for cls, name, outcome in thrown:
        if outcome != "Failed":
            continue
        reached[cls][before.get((cls, name), "absent")] += 1
        if before.get((cls, name)) == "Passed":
            survivors[cls].append(name)
    print(project, "tests that compile a broken fragment:", sum(sum(c.values()) for c in reached.values()),
          "still passing:", sum(len(v) for v in survivors.values()), "in", len(survivors), "classes")
    for cls in sorted(reached):
        print("   ", cls, "compile it", sum(reached[cls].values()), "still pass", len(survivors.get(cls, [])))
    for cls in sorted(survivors):
        for name in sorted(survivors[cls])[:4]:
            print("      PASSED", cls, "|", name[:190])
