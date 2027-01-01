"""APIL-241 QA: applies one named mutant to the checkout. Never merged."""
import sys

EXT = "src/Neemle.ApiLite.Runtime/ApiLiteExtensions.cs"
START = "src/Neemle.ApiLite.Runtime/Auth/Providers/AuthStartup.cs"
AUTH = "src/Neemle.ApiLite.Runtime/Auth/Providers/ApiLiteAuthOptions.cs"

FEED = "(protocols ?? []).SelectMany(p => p.Requires.Select(r => (p.Assembly, r, p.Surface)))"


def drop(surface):
    keep = f"(protocols ?? []).Where(p => p.Surface != AuthSurface.{surface})"
    return [
        (START, "var others = (protocols ?? []).SelectMany(", f"var others = {keep}.SelectMany("),
        (EXT, FEED, FEED.replace("(protocols ?? [])", keep)),
    ]


MUTANTS = {
    "none": [],
    "drop-grpc": drop("Grpc"),
    "drop-soap": drop("Soap"),
    "drop-websocket": drop("WebSocket"),
    "off-switch-ignored": [(EXT, ".Where(p => p.Enabled(options))", ".Where(p => p.Enabled is not null)")],
    "disabled-requirement-fed": [(
        EXT, "Require(services, options, modules, hosts, protocols);",
        "Require(services, options, modules, hosts, [.. ApiLiteRegistry.ProtocolModules]);")],
    "path-clash-removed": [(EXT, 'Refuse("two registrations claim one path", PathClashes(options, protocols));', "")],
    "path-case-sensitive": [(
        EXT, ".GroupBy(claim => claim.Path, StringComparer.OrdinalIgnoreCase)",
        ".GroupBy(claim => claim.Path, StringComparer.Ordinal)")],
    "headers-bypassed": [(EXT, "new ProtocolMapping(surface,", "new ProtocolMapping(app,")],
    "names-a-protocol-type": [(
        EXT, "foreach (var protocol in protocols) protocol.Map(mapping);",
        "_ = new SoapOptions();\n        foreach (var protocol in protocols) protocol.Map(mapping);")],
    "legacy-rest-mcp-only": [(AUTH, "Surfaces.All(s => s.State", "Surfaces.Take(2).All(s => s.State")],
}

for path, old, new in MUTANTS[sys.argv[1]]:
    with open(path, encoding="utf-8") as source:
        text = source.read()
    if text.count(old) != 1:
        raise SystemExit(f"{path}: expected exactly one {old!r}, found {text.count(old)}")
    with open(path, "w", encoding="utf-8") as source:
        source.write(text.replace(old, new))
    print(f"mutated {path}")
