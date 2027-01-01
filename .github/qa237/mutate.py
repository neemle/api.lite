"""QA APIL-237: applies one named mutant to the checkout. Never merged."""
import sys

ROOT = "src/Neemle.ApiLite.Generator/Protocols/OperationCall/"
EMIT = ROOT + "OperationCallEmit.cs"
ACTION = ROOT + "OperationCallAction.cs"
ANSWER = ROOT + "OperationCallAnswer.cs"

MUTANTS = {
    "controller-before-authentication": [
        (EMIT,
         "        .. OperationCallCaller.Statements(bindings, call),\n"
         "        .. OperationCallAction.Statements(bindings, call),\n",
         "        .. OperationCallAction.Statements(bindings, call).Take(1),\n"
         "        .. OperationCallCaller.Statements(bindings, call),\n"
         "        .. OperationCallAction.Statements(bindings, call).Skip(1),\n"),
    ],
    "request-token": [
        (ACTION, 'Enumerable.Repeat(Cs.Id("__ct"), call.Action.Tokens)',
         'Enumerable.Repeat(EndpointEmit.Ctx.Member("RequestAborted"), call.Action.Tokens)'),
    ],
    "mask-notfound-only": [
        (ANSWER, 'Cs.ConstantPattern(kind.Member("NotFound")), Cs.ConstantPattern(kind.Member("Forbidden"))));',
         'Cs.ConstantPattern(kind.Member("NotFound")), Cs.ConstantPattern(kind.Member("NotFound"))));'),
    ],
    "mask-keeps-the-status": [
        (ANSWER, 'Refusal(Statuses.Member("NotFound"), MaskedText(mask))',
         'Refusal(Mapped(kinds), MaskedText(mask))'),
    ],
    "mask-skipped": [
        (ANSWER,
         "var answers = mask is null ? new[] { kind } : new[] { Masked(bindings.OutcomeErrorKind, mask), kind };",
         "var answers = new[] { kind };"),
    ],
    "catch-dropped": [
        (ACTION,
         "var caught = bindings.UniqueViolationCatch.Length == 0 ? run : [Caught(bindings.UniqueViolationCatch, run)];",
         "var caught = run;"),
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
