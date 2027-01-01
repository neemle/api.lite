"""APIL-238 AC8: applies one named mutant to the checkout. Never merged."""
import sys

ROOT = "src/Neemle.ApiLite.Generator/Protocols/OperationCall/"
EMIT = ROOT + "OperationCallEmit.cs"
GATES = ROOT + "OperationCallGates.cs"
CALLER = ROOT + "OperationCallCaller.cs"
READER = ROOT + "OperationCallReader.cs"
AUDIT = "src/Neemle.ApiLite.Generator/DenialAuditEntity.cs"

ORDER = (
    "        return GateQuestions.InOrder(\n"
    "            Gates(action, source, denied),\n"
    "            [Admission(bindings, denied)],\n"
    "            EndpointEmit.Permission(action, denied));\n"
)


def ordered(first, second, third):
    return ORDER, f"        return GateQuestions.InOrder(\n            {first},\n            {second},\n            {third});\n"


GATE = "Gates(action, source, denied)"
STAGE = "[Admission(bindings, denied)]"
PERMISSION = "EndpointEmit.Permission(action, denied)"

MUTANTS = {
    "control": [],
    "caller-check-removed": [
        (CALLER,
         "        yield return Cs.If(CsEmit.IsNull(source.Caller.User), "
         "Cs.Body(OperationCallAnswer.Unauthenticated));\n",
         ""),
    ],
    "guid-check-removed": [
        (CALLER,
         "        if (CurrentUserEmit.Takes(bindings, action)) yield return CurrentUserEmit.Refusal(source);\n",
         ""),
    ],
    "actor-scope-removed": [
        (CALLER, "        if (bindings.ActorEnter.Length > 0) yield return EndpointEmit.Actor(bindings);\n", ""),
    ],
    "gates-removed": [(GATES, *ordered("[]", STAGE, PERMISSION))],
    "admission-removed": [(GATES, *ordered(GATE, "[]", PERMISSION))],
    "permission-removed": [(GATES, *ordered(GATE, STAGE, "[]"))],
    "gates-admission-swapped": [(GATES, *ordered(STAGE, GATE, PERMISSION))],
    "admission-permission-swapped": [(GATES, *ordered(GATE, PERMISSION, STAGE))],
    "gates-permission-swapped": [(GATES, *ordered(PERMISSION, STAGE, GATE))],
    "missing-text-id-asked": [
        (GATES, "            yield return TextIdSent(hook.Own.Token, source);\n",
         "            _ = TextIdSent(hook.Own.Token, source);\n"),
    ],
    "gate-refusal-ignored": [
        (GATES, "EndpointEmit.Gates(action, source, denied))", "EndpointEmit.Gates(action, source, () => []))"),
    ],
    "whole-controller-read-per-action": [
        (READER, "declarations, reads: reads).Actions;",
         "declarations, reads: reads).Actions;\n        _ = ApiGenerator.ReadController(method.ContainingType, declarations);"),
    ],
    "audit-entity-id-dropped": [
        (AUDIT, "Hooks(audit, plan) ? EndpointEmit.HookId(plan!)",
         "Hooks(audit, plan) ? EndpointEmit.GlobalTypeReference(\"System.Guid\").Member(\"Empty\")"),
    ],
    "audit-dropped": [(EMIT, "DenialAuditEntity.Filed(action, plan)", "null")],
    "mask-not-applied-to-gates": [(GATES, "OperationCallAnswer.Denied(mask)", "OperationCallAnswer.Denied(null)")],
    "answered-stage-as-forbidden": [
        (GATES, "[Cs.If(EndpointEmit.Unanswered, Cs.Body(denied())), OperationCallAnswer.StageAnswered]);",
         "denied());"),
    ],
    "unsendable-id-accepted": [(READER, "return fields.Count(x => x.Name == name) > 1", "return fields.Count() < 0")],
    "different-models-accepted": [
        (READER, "if (plans.Select(x => x?.Own.Token).Distinct().Count() > 1) return DifferentModels;",
         "if (plans.Count < 0) return DifferentModels;"),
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
