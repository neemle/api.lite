"""APIL-269 AC5: applies one named mutant to the checkout. Never merged."""
import sys

SHAPE = "src/Neemle.ApiLite.Generator/RequestShape.cs"

MUTANTS = {
    "nullable-object-body-flattened": [
        (SHAPE, "&& !body.Nullable && body.ThreeState", "&& body.ThreeState"),
    ],
    "gated-token-without-a-field": [
        (SHAPE, "return [new Field(plan.Own.Token, Place.Route, plan.Own.Token, null) { IdType = plan.Own.IdType }];",
         "return [];"),
    ],
    "clash-not-reported": [
        (SHAPE, ".Where(named => named.Count() > 1)", ".Where(named => named.Count() > int.MaxValue)"),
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
