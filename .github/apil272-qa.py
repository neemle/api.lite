"""APIL-272 QA: applies one named mutant to the checkout. Throwaway branch, never merged."""
import sys

HELPER = "src/Neemle.ApiLite.Runtime/Protocols/ProtocolAuthentication.cs"
STEP = "src/Neemle.ApiLite.Runtime/Auth/Chain/AuthChainStep.cs"
WALK = "src/Neemle.ApiLite.Runtime/Auth/Chain/ProviderWalk.cs"

MUTANTS = {
    "list-ignored-before-operation": (
        STEP,
        "Listed(allowed);\n        var services = ctx.RequestServices;",
        "Listed(null);\n        var services = ctx.RequestServices;",
    ),
    "list-ignored-for-operation": (
        HELPER, "await step.RunAsync(ctx, schemes);", "await step.RunAsync(ctx, (string?)null);",
    ),
    "pre-read-stores-principal": (
        STEP,
        "return outcome.Verdict == ChainVerdict.Authenticated ? null : outcome;",
        "if (outcome.Verdict == ChainVerdict.Authenticated) ChainStash.Write(ctx, outcome);\n"
        "            return outcome.Verdict == ChainVerdict.Authenticated ? null : outcome;",
    ),
    "provider-asked-twice": (
        WALK,
        "kept[provider] = (outcome, after == before ? StringValues.Empty : after);",
        "_ = (outcome, before, after);",
    ),
}

path, old, new = MUTANTS[sys.argv[1]]
with open(path, encoding="utf-8") as source:
    text = source.read()
if text.count(old) != 1:
    raise SystemExit(f"{path}: expected exactly one {old!r}, found {text.count(old)}")
with open(path, "w", encoding="utf-8") as source:
    source.write(text.replace(old, new))
print(f"mutated {path}")
