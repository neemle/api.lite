import sys

D = "src/Neemle.ApiLite.Generator/Protocols/"
MUTANTS = {
    "input-suffix-dropped": [
        (D + "ProtocolNames.cs", 'Input(string type) => type + "Input";', "Input(string type) => type;"),
    ],
    "duplicate-operation-accepted": [
        (D + "ProtocolNameChecks.cs", "            .Concat(SameOperations(operations))\n", ""),
    ],
    "invalid-name-passed-through": [
        (D + "ProtocolNames.cs", "(protocol == Grpc ? Identifier : AsciiXmlName).IsMatch(name);",
         "(protocol == Grpc ? Identifier : AsciiXmlName).IsMatch(name) || name.Length >= 0;"),
        (D + "ProtocolNames.cs", "protocol == Grpc ? Identifier.IsMatch(name) : IsXmlName(name);",
         "(protocol == Grpc ? Identifier.IsMatch(name) : IsXmlName(name)) || name.Length >= 0;"),
    ],
    "control": [],
}

for path, old, new in MUTANTS[sys.argv[1]]:
    text = open(path, encoding="utf-8").read()
    if text.count(old) != 1:
        sys.exit("the text to mutate is not found once in " + path)
    open(path, "w", encoding="utf-8").write(text.replace(old, new))
