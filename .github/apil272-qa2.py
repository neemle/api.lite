"""APIL-272 QA: applies one named mutant to ProviderWalk.cs. Throwaway branch, never merged."""
import sys

WALK = "src/Neemle.ApiLite.Runtime/Auth/Chain/ProviderWalk.cs"

MUTANTS = {
    "header-not-put-back": ("        headers.WWWAuthenticate = before;\n", ""),
    "mark-not-stripped": (
        ': text.Replace(Mark + ",", "", StringComparison.Ordinal).Replace(Mark, "", StringComparison.Ordinal)\n'
        "                .Trim(',');",
        ": text;",
    ),
    "provider-asked-twice": (
        "kept[provider] = answer = await ObserveAsync(", "answer = await ObserveAsync(",
    ),
}

old, new = MUTANTS[sys.argv[1]]
with open(WALK, encoding="utf-8") as source:
    text = source.read()
if text.count(old) != 1:
    raise SystemExit(f"{WALK}: expected exactly one {old!r}, found {text.count(old)}")
with open(WALK, "w", encoding="utf-8") as source:
    source.write(text.replace(old, new))
print(f"mutated {WALK}")
