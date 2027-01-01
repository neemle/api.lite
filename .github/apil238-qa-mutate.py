import sys

CALL = "src/Neemle.ApiLite.Generator/Protocols/OperationCall/"
GATES = CALL + "OperationCallGates.cs"
EMIT = CALL + "OperationCallEmit.cs"
MASKING = "src/Neemle.ApiLite.Generator/RefusalMasking.cs"
TOKEN = "src/Neemle.ApiLite.Runtime/Protocols/CallToken.cs"

REPLACED = {
    "control": [],
    "mask-not-applied-to-admission": [
        (GATES, "[Admission(bindings, denied)],",
         "[Admission(bindings, () => [OperationCallAnswer.Denied(null)])],"),
    ],
    "mask-not-applied-to-permission": [
        (GATES, "EndpointEmit.Permission(action, denied));",
         "EndpointEmit.Permission(action, () => [OperationCallAnswer.Denied(null)]));"),
    ],
    "refused-audit-filed": [(EMIT, "DenialAuditEntity.Filed(action, plan)", "DenialAuditEntity.Declared(action, plan)")],
}

APPENDED = {
    "emitter-names-authorizer": (
        MASKING, '\ninternal static class QaProbe { internal const string Named = "global::Neemle.ApiLite.IAuthorizer"; }\n'),
    "emitter-names-security-attribute": (
        MASKING, '\ninternal static class QaProbe { internal const string Named = "Neemle.ApiLite.AuthorizeAttribute"; }\n'),
    "runtime-names-admission-stage": (
        TOKEN, "\ninternal static class QaProbe { internal const string Named = nameof(IAdmissionStage); }\n"),
}

name = sys.argv[1]
if name in APPENDED:
    path, added = APPENDED[name]
    with open(path, "a", encoding="utf-8") as source:
        source.write(added)
    print(f"mutated {path}")
else:
    for path, old, new in REPLACED[name]:
        with open(path, encoding="utf-8") as source:
            text = source.read()
        if text.count(old) != 1:
            raise SystemExit(f"{path}: expected exactly one {old!r}, found {text.count(old)}")
        with open(path, "w", encoding="utf-8") as source:
            source.write(text.replace(old, new))
        print(f"mutated {path}")
