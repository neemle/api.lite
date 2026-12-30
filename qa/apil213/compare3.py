"""Round three summary."""
import collections
import difflib
import pathlib
import re
import sys
import xml.etree.ElementTree as ET

out = pathlib.Path(sys.argv[1]) / "head"
NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"

for project in ("UnitTests", "IntegrationTests"):
    path = out / "trx" / (project + ".trx")
    if path.exists():
        print(project, dict(collections.Counter(
            r.get("outcome") for r in ET.parse(path).getroot().iter(NS + "UnitTestResult"))))
    else:
        print(project, "MISSING trx")

records = []
for path in (out / "excused").glob("*"):
    caller = path.name.split("__")[0]
    lines = [l.split("\t") for l in path.read_text().split("\n")]
    why = lines[0][1]
    entries = [l[1] for l in lines if l[0] == "E"]
    errors = [(l[1], l[2], l[3] if len(l) > 3 else "") for l in lines if l[0] == "X"]
    records.append((caller, why, entries, errors))

print("=== opt-outs: what each one let through")
opted = collections.defaultdict(list)
for caller, why, entries, errors in records:
    if why != "-":
        opted[(why, tuple(entries))].append((caller, errors))
print("opt-outs exercised:", len(opted))
for (why, entries), found in sorted(opted.items(), key=lambda kv: kv[1][0][0]):
    using = [f for f in found if any(rule == "M" for _, rule, _ in f[1])]
    callers = sorted({c for c, _ in found})
    messages = collections.Counter(e for _, errs in found for e, rule, _ in errs if rule == "M")
    matched = {named for _, errs in found for _, rule, named in errs if rule == "M"}
    unexcused = sum(1 for _, errs in found for _, rule, _ in errs if rule == "U")
    print("--", ",".join(callers), "|", why)
    print("   distinct fixtures given the opt-out:", len(found), "| with an excused error:", len(using),
          "| errors no rule excused:", unexcused)
    for message, times in messages.most_common():
        print("     ", times, "x", message[:200])
    stale = [e for e in entries if e not in matched]
    if stale:
        print("      NEVER MATCHED:", stale)

for rule, label in (("G", "a 'Generated member"), ("S", "a JsonSerializerContext body")):
    print("=== blanket excuse:", label)
    messages, callers = collections.Counter(), collections.defaultdict(set)
    ids = collections.Counter()
    for caller, why, entries, errors in records:
        for error, r, _ in errors:
            if r != rule:
                continue
            shape = re.sub(r"'[^']*\.(?=[A-Za-z0-9_]+')", "'", error)
            messages[shape] += 1
            callers[shape].add(caller)
            ids[error.split(" ")[0]] += 1
    print("ids:", dict(ids), "distinct shapes:", len(messages))
    for message, times in messages.most_common(60):
        print("     ", times, "x", message[:190], "|", ",".join(sorted(callers[message]))[:120])

print("=== compilations made around the harness")
total, bad, sample = collections.Counter(), collections.Counter(), {}
for path in (out / "direct").glob("*"):
    cls = path.name.split("__")[0]
    lines = path.read_text().split("\n")
    total[cls] += 1
    if lines[0] != "0":
        bad[cls] += 1
        sample.setdefault(cls, lines[1:3])
print("distinct", sum(total.values()), "in", len(total), "classes; with errors", sum(bad.values()), "in", len(bad))
for cls in sorted(bad):
    print("   ", cls, bad[cls], "of", total[cls], "|", " ;; ".join(sample[cls])[:240])

print("=== generated text with ASP.NET referenced, against without")
pairs = sorted(p for p in (out / "web").glob("*.with"))
same = 0
shown = collections.Counter()
for path in pairs:
    other = path.with_suffix(".without")
    a, b = other.read_text().split("\n"), path.read_text().split("\n")
    test = path.name.split("__")[0]
    if a == b:
        same += 1
        continue
    shown[test] += 1
    if shown[test] > 2:
        continue
    print("--", path.stem, "| lines without", len(a), "with", len(b), "| reports without", a[0], "| with", b[0])
    changed = [l for l in difflib.unified_diff(a[1:], b[1:], lineterm="", n=0)
               if l[:1] in "+-" and l[:3] not in ("+++", "---")]
    print("   changed lines:", len(changed))
    for line in changed[:40]:
        print("     ", line[:200])
print("pairs", len(pairs), "identical", same, "different", dict(shown))
