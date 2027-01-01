import pathlib
import sys

GENERATOR = "src/Neemle.ApiLite.Generator/"
SHARED = GENERATOR + "RegistrationGenerator.cs"
HELPER = GENERATOR + "Protocols/ProtocolRegistrationEmit.cs"

MUTANTS = {
    "probe": None,
    "no-authorizer": (SHARED, 'needed.Needs.Add(("Neemle.ApiLite.IAuthorizer", site));', "_ = site;"),
    "no-authenticator": (SHARED, 'needed.Needs.Add(("Neemle.ApiLite.IAuthenticator", site));', ""),
    "no-model-services": (
        SHARED,
        "plan.Services(a.Permission is not null).Select(",
        "plan.Services(a.Permission is not null).Take(0).Select(",
    ),
    "no-denial-audit": (SHARED, "needed.Needs.Add((ModelHooks.Plain(audit.Service), site));", ""),
    "no-constructor": (SHARED, 'needed.Needs.Add((key, seam.Controller.Type + " (constructor)"));', ""),
    "protocol-drops-one": (HELPER, "requires.ToArray()", "requires.Skip(1).ToArray()"),
    "emit-with-none": (HELPER, "if (read.Count > 0) spc.AddSource", "spc.AddSource"),
    "one-shared-file": (
        HELPER,
        '"ApiLite.Registration." + surface + ".g.cs"',
        '"ApiLite.Registration.Protocol.g.cs"',
    ),
}

mutant = MUTANTS[sys.argv[1]]
if mutant is not None:
    path, old, new = mutant
    file = pathlib.Path(path)
    text = file.read_text(encoding="utf-8-sig")
    if text.count(old) != 1:
        sys.exit(f"{sys.argv[1]}: expected one match, found {text.count(old)}")
    file.write_text(text.replace(old, new), encoding="utf-8")
