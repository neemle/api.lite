"""APIL-235 AC6: apply one mutant to the sources. The text to replace must occur exactly once."""
import pathlib
import sys

PROTOCOLS = "src/Neemle.ApiLite.Runtime/Protocols/"

MUTANTS = {
    "deadline-not-linked": (
        "CallToken.cs",
        "CreateLinkedTokenSource(aborted, deadline?.Token ?? CancellationToken.None)",
        "CreateLinkedTokenSource(aborted)",
    ),
    "exception-text-sent": (
        "ProtocolFault.cs",
        '"A protocol call failed");\n            return Answer();',
        '"A protocol call failed");\n            return new(CallStatus.Internal) { Text = failure.Message };',
    ),
    "default-below-rest": (
        "ProtocolOptions.cs",
        "DefaultMessageBytes = 30_000_000;",
        "DefaultMessageBytes = 4_194_304;",
    ),
}

name, old, new = MUTANTS[sys.argv[1]]
path = pathlib.Path(PROTOCOLS + name)
source = path.read_text(encoding="utf-8")
if source.count(old) != 1:
    sys.exit(f"{sys.argv[1]}: the text to replace occurs {source.count(old)} times in {path}")
path.write_text(source.replace(old, new), encoding="utf-8")
print(f"{sys.argv[1]} applied to {path}")
