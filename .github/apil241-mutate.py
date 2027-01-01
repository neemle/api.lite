"""APIL-241 AC8: applies one named mutant to the checkout; "check" only counts the targets. Never merged."""
import sys

EXTENSIONS = "src/Neemle.ApiLite.Runtime/ApiLiteExtensions.cs"
STARTUP = "src/Neemle.ApiLite.Runtime/Auth/Providers/AuthStartup.cs"

FEED = ".Concat((protocols ?? []).SelectMany(p => p.Requires.Select(r => (p.Assembly, r, p.Surface))))"

MUTANTS = {
    # One surface missing from both feeds of the start-up checks.
    "one-surface-missing-from-the-feed": [
        (STARTUP, "var others = (protocols ?? []).SelectMany(",
         "var others = (protocols ?? []).Where(p => p.Surface != AuthSurface.Soap).SelectMany("),
        (EXTENSIONS, FEED,
         FEED.replace("(protocols ?? [])", "(protocols ?? []).Where(p => p.Surface != AuthSurface.Soap)")),
    ],
    "refusals-without-the-feed": [(STARTUP, ".. others[surface],", "")],
    "missing-without-the-feed": [(EXTENSIONS, FEED, "")],
    "path-clash-check-removed": [
        (EXTENSIONS, 'Refuse("two registrations claim one path", PathClashes(options, protocols));', ""),
    ],
    "off-switch-ignored": [(EXTENSIONS, ".Where(p => p.Enabled(options))", ".Where(p => p.Enabled is not null)")],
    "response-headers-bypassed": [(EXTENSIONS, "new ProtocolMapping(surface,", "new ProtocolMapping(app,")],
}

name = sys.argv[1]
check = name == "check"
for path, old, new in [edit for edits in MUTANTS.values() for edit in edits] if check else MUTANTS[name]:
    with open(path, encoding="utf-8") as source:
        text = source.read()
    if text.count(old) != 1:
        raise SystemExit(f"{path}: expected exactly one {old!r}, found {text.count(old)}")
    if not check:
        with open(path, "w", encoding="utf-8") as source:
            source.write(text.replace(old, new))
        print(f"mutated {path}")
print("targets found")
