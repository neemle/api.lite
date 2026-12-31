"""APIL-270 AC5: applies one named mutant to the checkout. Never merged."""
import sys

BINDING = "src/Neemle.ApiLite.Generator/ArgumentSource.cs"
EMIT = "src/Neemle.ApiLite.Generator/EndpointEmit.cs"

MUTANTS = {
    # The REST source bypassed by one parameter kind.
    "route-reads-the-request": [
        (BINDING, "RouteBinding.Bind(p.Name, p.Name, p.QueryType, p.QueryRequired, source);",
         "RouteBinding.Bind(p.Name, p.Name, p.QueryType, p.QueryRequired, EndpointEmit.Rest);"),
    ],
    # The refusal sink ignored: every refusal of a value is answered as REST answers it.
    "sink-ignored": [
        (EMIT, "Cs.If(condition, Cs.Body(source.Refuse(text)));",
         "Cs.If(condition, Cs.Body(Rest.Refuse(text)));"),
    ],
    # The refusal sink not asked at all for a text sent twice.
    "repeat-not-refused": [
        (EMIT, "private static CsStatement SuppliedOnce(CsExpression values, string message, ArgumentSource source) "
               "=> Refuse(\n        Cs.Binary(CsOperator.GreaterThan, values.Member(\"Count\"), Cs.Literal(1)), "
               "message, source);",
         "private static CsStatement SuppliedOnce(CsExpression values, string message, ArgumentSource source) "
         "=> Cs.If(\n        Cs.Binary(CsOperator.GreaterThan, values.Member(\"Count\"), Cs.Literal(1)), Cs.Body());"),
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
