import sys

ROOT = "src/Neemle.ApiLite.Generator/Protocols/OperationCall/"
ARGUMENTS = ROOT + "OperationCallArguments.cs"
EMIT = ROOT + "OperationCallEmit.cs"
SOURCE = ROOT + "OperationCallSource.cs"
REFUSAL = ROOT + "OperationCallRouteRefusal.cs"
ROUTE = ROOT + "OperationCallRoute.cs"

BOUND = "ArgumentBinding.Of(p, plan, source)), action, p, plan, audit);"


def without(bound):
    return (ARGUMENTS, BOUND,
            "ArgumentBinding.Of(p.Doc is { } d ? p with { Doc = d with { %s = null } } : p, plan, source)), "
            "action, p, plan, audit);"
            % bound)


ZERO = 'McpToolEmit.New(EndpointEmit.GlobalType(TextValues), Cs.Literal("0"))'
PAIR = ("new global::System.Collections.Generic.KeyValuePair<string, "
        "global::Microsoft.Extensions.Primitives.StringValues>(")
FILLED = (
    'Cs.RawExpression("global::System.Linq.Enumerable.UnionBy(__call__request.Values, new[] { "\n'
    '            + string.Join(", ", action.Params.Where(x => x.Kind == "query")\n'
    '                .Select(x => "' + PAIR + '\\"" + x.Name + "\\", \\"0\\")"))\n'
    '            + " }, x => x.Key, global::System.StringComparer.OrdinalIgnoreCase)")')

GATES = "            .. OperationCallGates.Statements(settings.Bindings, action, source, call.Mask),\n"
LOOKUP = "            .. OperationCallSource.Lookup(call.Action),\n            .. action.Bindings,\n"
LATE = (
    "            .. OperationCallGates.Statements(\n"
    "                settings.Bindings, action with { Permission = null }, source, call.Mask),\n"
    + LOOKUP +
    "            .. EndpointEmit.Permission(action, () => [OperationCallAnswer.Denied(call.Mask)]),\n")

MUTANTS = {
    "control": [],
    "minimum-skipped": [without("Minimum")],
    "maximum-skipped": [without("Maximum")],
    "absent-route-as-zero": [
        (SOURCE, ": read.Call(Values, Cs.Literal(name));", ": read.Call(Values, Cs.Literal(name), " + ZERO + ");"),
    ],
    "absent-query-as-zero": [
        (SOURCE, 'Linq.Member("GroupBy").Call(Values,', 'Linq.Member("GroupBy").Call(' + FILLED + ","),
    ],
    "arguments-before-permission": [(EMIT, GATES + LOOKUP, LATE)],
    "required-route-accepted": [
        (ARGUMENTS, "(token.Required && unrefused)", "(token.Required && token.Name.Length == 0)"),
    ],
    "decimal-rule-dropped": [(ARGUMENTS, 'Contains("decimal")', 'Contains("none")')],
    "required-catch-all-accepted": [
        (ROUTE, '(constraints.Contains("required") || !open)', "!open"),
    ],
    "empty-optional-not-compared": [
        (REFUSAL, "x.RuleOnEmpty(Parsed(x.Name, action)) is not null))", "x.Name.Length == 0))"),
    ],
    "gate-token-not-compared": [
        (REFUSAL, ".Where(x => ReadAs(x.Name, action, plan) is not null)",
         ".Where(x => action.Params.Any(p => p.Name == x.Name))"),
    ],
    "route-default-dropped": [(SOURCE, ".Default is { } fallback", ".Default is { Length: 0 } fallback")],
    "query-names-cased": [(SOURCE, 'Member("OrdinalIgnoreCase")', 'Member("Ordinal")')],
    "differing-routes-accepted": [
        (REFUSAL, "routed.Select(x => x.Params).Distinct().Count() > 1",
         "routed.Select(x => x.Params).Distinct().Count() > 9"),
        (REFUSAL, "absences.Distinct().Count() > 1",
         "absences.Distinct().Count() > 9"),
    ],
    "empty-optional-accepted": [(ARGUMENTS, "is { } rule)", "is { Length: 0 } rule)")],
    "route-rules-skipped": [
        (ARGUMENTS, BOUND,
         'ArgumentBinding.Of(p.Kind == "route" ? p with { Doc = null } : p, plan, source)), action, p, plan, audit);'),
    ],
    "route-read-after-permission": [
        ("src/Neemle.ApiLite.Generator/ArgumentBinding.cs", "if (!bound.RouteValue || !asks || keyed) return bound;",
         "if (!bound.RouteValue || !asks || keyed || p.Name.Length > 0) return bound;"),
    ],
    "mcp-route-rule-after-permission": [
        ("src/Neemle.ApiLite.Generator/McpToolGenerator.cs", "(RouteValue(action, p) ? routeChecks : bodyChecks)",
         "(RouteValue(action, p) && p.Name.Length == 0 ? routeChecks : bodyChecks)"),
    ],
    "router-rule-accepted": [(REFUSAL, 'x != checkedAs && x != "required"', "x.Length < 0")],
}

for path, old, new in MUTANTS[sys.argv[1]]:
    with open(path, encoding="utf-8") as source:
        text = source.read()
    if text.count(old) != 1:
        raise SystemExit(f"{path}: expected exactly one {old!r}, found {text.count(old)}")
    with open(path, "w", encoding="utf-8") as source:
        source.write(text.replace(old, new))
    print(f"mutated {path}")
