"""APIL-236 AC7: applies one named mutant to the checkout. Never merged."""
import sys

GENERATOR = "src/Neemle.ApiLite.Generator/Protocols/ProtocolGenerator.cs"
RUNNER = "src/Neemle.ApiLite.Runner/Runner.cs"

MUTANTS = {
    "output-without-marker": [
        (GENERATOR, "        var standDown = context.Flag();\n",
         "        var standDown = context.Flag();\n"
         "        context.RegisterSourceOutput(context.CompilationProvider,\n"
         "            static (spc, _) => spc.AddSource(\"ApiLite.Protocols.g.cs\", \"// mutant\"));\n"),
    ],
    "verb-check-removed": [
        (GENERATOR, "if (!method.GetAttributes().Any(a => OperationReader.VerbOf(a) is not null))",
         "if (method.Name.Length == 0)"),
    ],
    "not-in-runner": [
        (RUNNER, "        new Neemle.ApiLite.Generator.ProtocolGenerator().AsSourceGenerator(),\n", ""),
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
