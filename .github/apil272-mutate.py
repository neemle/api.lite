"""APIL-272 AC5: applies one named mutant to the checkout; "check" only counts the targets. Never merged."""
import sys

HELPER = "src/Neemle.ApiLite.Runtime/Protocols/ProtocolAuthentication.cs"
STEP = "src/Neemle.ApiLite.Runtime/Auth/Chain/AuthChainStep.cs"

WALK = "src/Neemle.ApiLite.Runtime/Auth/Chain/ProviderWalk.cs"

MUTANTS = {
    # The mark is left in a header the provider replaced.
    "mark-kept": [
        (WALK, ": text.Replace(Mark + \",\", \"\", StringComparison.Ordinal).Replace(Mark, \"\", StringComparison.Ordinal)\n"
               "                .Trim(',');",
         ": text;"),
    ],
    # The helper ignores the operation's scheme list; REST, the oracle, keeps it.
    "scheme-list-ignored": [
        (HELPER, "await step.RefusalAsync(ctx, list)", "await step.RefusalAsync(ctx, null)"),
        (HELPER, "await step.RunAsync(ctx, schemes);", "await step.RunAsync(ctx, (string?)null);"),
        (HELPER, "!AuthChainStep.HostMayServe(schemes)", "!AuthChainStep.HostMayServe(null)"),
    ],
    # The walk before the operation is known stores the caller it found.
    "pre-read-stores-principal": [
        (STEP, "return outcome.Verdict == ChainVerdict.Authenticated ? null : outcome;",
         "if (outcome.Verdict == ChainVerdict.Authenticated) ChainStash.Write(ctx, outcome);\n"
         "            return outcome.Verdict == ChainVerdict.Authenticated ? null : outcome;"),
    ],
    # No answer is kept, so a later walk asks the provider again.
    "provider-asked-twice": [
        (HELPER, "ProviderWalk.KeepAnswers(ctx);", ""),
    ],
}

name = sys.argv[1]
check = name == "check"
for path, old, new in [edit for edits in MUTANTS.values() for edit in edits] if check else MUTANTS[name]:
    with open(path, encoding="utf-8") as source:
        text = source.read()
    if text.count(old) != 1:
        raise SystemExit(f"{path}: expected exactly one {old!r}, found {text.count(old)}")
    if not check:
        with open(path, "w", encoding="utf-8") as source:
            source.write(text.replace(old, new))
        print(f"mutated {path}")
print("targets found")
