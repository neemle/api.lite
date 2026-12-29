# THROWAWAY (APIL-219): one mutant of the generator, applied to the tree given. Every anchor must be found once.
import pathlib
import sys

GENERATOR = "src/Neemle.ApiLite.Generator/"

MUTANTS = {
    # AC5: a masked refusal becomes a plain one (the action's NotFound or Forbidden answers with its own words).
    "m1a-mask-plain": ("McpToolGenerator.cs", """                maskExpr,
                ToolError(message, Envelope(kind, message))))));""", """                ToolError(message, Envelope(kind, message)),
                ToolError(message, Envelope(kind, message))))));"""),
    # AC5: the refusal the shared builder writes for MCP loses its Forbidden envelope.
    "m1b-gate-refusal-plain": ("McpToolGenerator.Access.cs",
        "() => [Cs.Return(Refusal(ForbiddenText))];",
        "() => [Cs.Return(ToolError(Cs.Literal(ForbiddenText)))];"),
    # AC5: the id is taken from another argument.
    "m2-id-from-first-argument": ("McpToolGenerator.Access.cs",
        "model => Plain(ModelHooks.Kind(model.IdType), Present(use)),",
        "model => Plain(ModelHooks.Kind(model.IdType), Present(use with { Index = 0 })),"),
    # AC5: the permission question is dropped for the Resolved class.
    "m3a-no-permission-resolved": ("McpToolGenerator.Permission.cs",
        "            yield return RootCheck(permission, row, input, asks, n);",
        "            if (!asks[n].Use.Resolved) yield return RootCheck(permission, row, input, asks, n);"),
    # AC5: the permission question is dropped for the Unscoped class.
    "m3b-no-permission-unscoped": ("McpToolGenerator.Permission.cs",
        "        if (plain is not null) yield return plain;",
        "        if (plain is not null && plan.Uses.Count > 0) yield return plain;"),
    # AC5: the denial audit is lost on MCP only.
    "m4-no-denial-audit": ("McpToolGenerator.Permission.cs",
        "GateQuestions.Denied(hook, row, source, Forbidding())",
        "GateQuestions.Denied(hook, null, source, Forbidding())"),
    # AC4: the MCP writer builds its own permission question; the output is the same, only the names test can see it.
    "m5-own-permission-call": ("McpToolGenerator.Permission.cs",
        "Cs.Var(granted, GateQuestions.PermissionQuestion(hook, permission, source)),",
        "Cs.Var(granted, ask.Root.Methods.Permission is { } own\n"
        "                ? Cs.Await(ServiceOf(ask.Root.Service).Member(own).Call(\n"
        "                    Cs.Id(\"__uid\"), Plain(ModelHooks.Kind(ask.Root.IdType), ask.Value), Cs.Literal(permission)))\n"
        "                : GateQuestions.PermissionQuestion(hook, permission, source)),"),
    # AC4: the name a listed read hands on is written into a call; the output is the same.
    "m6-question-name-into-call": ("McpToolGenerator.Access.cs",
        "var (method, argument) = Question(input.Security, input.Declarations, use.Model);",
        "var (method, argument) = Question(input.Security, input.Declarations, use.Model);\n"
        "        _ = method is null ? null : Cs.Id(\"x\").Member(method);"),
}

tree, name = sys.argv[1], sys.argv[2]
file, old, new = MUTANTS[name]
path = pathlib.Path(tree) / GENERATOR / file
text = path.read_text()
assert text.count(old) == 1, f"{name}: anchor found {text.count(old)} times"
path.write_text(text.replace(old, new))
print(f"applied {name} to {file}")
