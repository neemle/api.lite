import sys

D = "src/Neemle.ApiLite.Generator/Protocols/"
NAMES = D + "ProtocolNames.cs"
CHECKS = D + "ProtocolNameChecks.cs"
MUTANTS = {
    "input-suffix-dropped": [(NAMES, 'Input(string type) => type + "Input";', "Input(string type) => type;")],
    "duplicate-operation-accepted": [(CHECKS, "            .Concat(SameOperations(operations))\n", "")],
    "invalid-name-passed-through": [
        (NAMES, "(protocol == Grpc ? Identifier : AsciiXmlName).IsMatch(name);",
         "(protocol == Grpc ? Identifier : AsciiXmlName).IsMatch(name) || name.Length >= 0;"),
        (NAMES, "protocol == Grpc ? Identifier.IsMatch(name) : IsXmlName(name);",
         "(protocol == Grpc ? Identifier.IsMatch(name) : IsXmlName(name)) || name.Length >= 0;"),
    ],
    "duplicate-service-accepted": [(CHECKS, "            .Concat(SameServices(operations))\n", "")],
    "signature-refusals-dropped": [
        (CHECKS, "operations.SelectMany(one => one.Action.Refusals.Select(reason => OfAction(one, reason)))",
         "operations.SelectMany(one => one.Action.Refusals.Take(0).Select(reason => OfAction(one, reason)))"),
    ],
    "control": [],
}

for path, old, new in MUTANTS[sys.argv[1]]:
    text = open(path, encoding="utf-8").read()
    if text.count(old) != 1:
        sys.exit("the text to mutate is not found once in " + path)
    open(path, "w", encoding="utf-8").write(text.replace(old, new))
