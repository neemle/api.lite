import collections, difflib, hashlib, pathlib, re, sys

def load(folder):
    held = {}
    count = collections.Counter()
    for file in pathlib.Path(folder).iterdir():
        # The endpoint class is named after the assembly, which a test names with a random suffix.
        text = re.sub(r"class \w+Endpoints\b", "class AsmEndpoints", file.read_text(encoding="utf-8-sig"))
        text = re.sub(r"[0-9a-f]{32}", "G", text)
        key = hashlib.sha256(text.encode()).hexdigest()
        held[key] = text
        count[key] += 1
    return held, count

base, base_count = load(sys.argv[1])
head, head_count = load(sys.argv[2])
bodies = [t for t in head.values() if "HasJsonContentType" in t]
print("generated files base/head:", sum(base_count.values()), sum(head_count.values()))
print("distinct sources base/head:", len(base), len(head))
print("distinct sources that read a body:", len(bodies))
for word in ["__missing", "ReadBodyAsync", "ReadFromJsonAsync", "ConfiguredMapBody", "__vsink", "__verr", "ListBody",
             "FindAllAsync", "HasKnownCharset", "ValidateRest", "CollectRest", "request body required"]:
    print("  distinct sources holding", word, sum(1 for t in head.values() if word in t))
only_base = sorted(set(base) - set(head))
only_head = sorted(set(head) - set(base))
print("only in base:", len(only_base), "only in head:", len(only_head))
print("same multiset:", base_count == head_count)
for left, right in list(zip(only_base, only_head))[:3]:
    sys.stdout.writelines(list(difflib.unified_diff(
        base[left].splitlines(True), head[right].splitlines(True), "base", "head"))[:80])
sys.exit(1 if only_base or only_head else 0)
