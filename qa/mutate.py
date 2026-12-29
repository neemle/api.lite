# THROWAWAY (APIL-220 QA): one mutant of a plan field that Build consumes. The anchor must be found once.
import pathlib
import sys

PLAN = "src/Neemle.ApiLite.Generator/ArgumentPlan.cs"
MUTANTS = {
    "q1-demand-list-lost": ("return ArgumentDemand.List;", "return ArgumentDemand.None;"),
    "q2-demand-marked-lost": ("? ArgumentDemand.Marked : ArgumentDemand.None;", "? ArgumentDemand.None : ArgumentDemand.None;"),
    "q3-rules-lost": ("[.. enforced.Where(rule => rule.Member == member.Name)]);", "[]);"),
    "q4-validated-lost": ("with { Validated = validated };", "with { Validated = false };"),
    "q5-parameter-doc-lost": ("Doc = ApiParams.Read(p),", "Doc = null,"),
    "q6-map-role-lost": ("if (ConfiguredMapContainer.Marks(member) is not null) return entry with { Role = ArgumentRole.Map };", ""),
    "q7-caller-role-lost": ("return [Supplied(p, ArgumentRole.Caller)];", "return [Supplied(p, ArgumentRole.Scalar)];"),
    "q8-pat-role-lost": ("return [Supplied(p, ArgumentRole.Pat)];", "return [Supplied(p, ArgumentRole.Scalar)];"),
}

tree, name = sys.argv[1], sys.argv[2]
old, new = MUTANTS[name]
path = pathlib.Path(tree) / PLAN
text = path.read_text()
assert text.count(old) == 1, f"{name}: anchor found {text.count(old)} times"
path.write_text(text.replace(old, new))
print(f"applied {name}")
