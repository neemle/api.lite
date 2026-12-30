# Generators that work with the ApiLite generators

This page is for the author of a generator that adds to a type the ApiLite generators read, and for the author of a
project that builds with such a generator. It states what the ApiLite generators can and cannot see, the routes that
make a member visible to them, the warning that reports a member that was missed, and exactly where that warning stops.
It is about a body type: a request body, an `Outcome<T>` value, an `[McpEnvelope]` or an MCP argument shape, and every
source type those reach.

## The visibility rule

The ApiLite generators read the compilation as it stood before any generator ran. Generators of one compiler run never
see each other's output, so a member another generator adds to a type (a property in a `partial` declaration it writes)
is not read by:

- the JSON codec of `ApiLite.JsonCodecs.g.cs`, which therefore neither reads nor writes it;
- the OpenAPI schema and the MCP schemas, which do not list it;
- the validator in `ApiLite.Validators.g.cs`, which checks no rule on it;
- the manifest of seen members (below), which lists no line for it.

The type itself compiles, and so does the endpoint that takes it. The member is simply absent from everything the
ApiLite generators write. Nothing the compiler reports says so unless APILITE031 does (below). A member that is in the
compilation is still subject to each artifact's own rules: for example, a validator is written only for a type declared
in source that no generic type encloses.

## Pre-compile mode reads other generators

With `ApiLitePreCompile=true` the ApiLite generators run before the compiler, and their runner runs the project's other
generators first: the members and the values they add are read as if they were written in source. Nothing is asked of
the other generator, and nothing names it. [Pre-compile mode](precompile.md#other-generators) states how, what it costs
and where it stops. This is the route for a generator that only runs inside the compiler.

## The default mode: another generator's work is not read

In the default mode the ApiLite generators run inside the compiler, where no generator sees another's output. A value
or member another generator supplies is **not supported** there. The symptoms, for a value that is a constant or a type
the other generator declares:

| What the value is used in | What happens in the default mode |
| --- | --- |
| an `[ApiParam]` argument (`MinLength`, `Maximum`, `Format`, `Single` and the like) | silently left out, as if the argument were not written; a description, `ValuesFrom` or `NumbersFrom` can be refused with `APILITE012` or `APILITE007` |
| `[ApiParam]` `Values` | the ApiLite generators stop with an exception, which the package turns into the build error `CS8785` |
| a constructor default (`int N = Other.N`) | a body that leaves the member out does not get the default |
| the value of an enum member | the member is missing from the published set, and its name is refused |
| the argument of an attribute named by `JsonLiteNameAttributes` | the member's wire name is its own name |
| a property that `[McpSchemaConst]` states, returning a different constant | `APILITE013` is not reported |
| a member added to a body type | absent from everything generated; `APILITE031` reports it |

There are two ways out: set `ApiLitePreCompile=true`, or write the value or the member in source.

## Three routes to a visible member in either mode

A member is read in any mode when it is in the compilation the ApiLite generators receive. There are three ways to put
it there.

1. **Materialize the members as compile items before the compiler.** The peer writes its output to files and adds them
   to `@(Compile)` in a target that runs before the compiler, and, when the project sets `ApiLitePreCompile` (see
   [pre-compile mode](precompile.md)), before the `ApiLitePreCompile` target, which reads `@(Compile)` and hands it to
   the runner. The files are then ordinary source: the members are in the compilation the ApiLite generators read, so
   each artifact treats them by its own rules (below), the manifest lists them and APILITE031 stays silent. This route
   is open to a peer that ships a step
   that runs before the compiler (a pre-compile step or a runner of its own). It is not open to a generator that only
   runs inside the compiler: such a generator cannot write files before the compiler it runs in has started, so this
   page does not suggest that it can follow route 1.
2. **Embed an emitter library, the way Neemle.ApiLite embeds the Neemle.JsonLite emitter** (see [JSON](json.md)). The
   peer publishes the code that emits its members as a library and the package that embeds it runs it, and the peer's
   own generator stands down in that assembly (`JsonLiteEmbedded=true` is how Neemle.JsonLite's does). Embedding does
   not by itself put the members in front of every reader: the integration must hand them to each ApiLite generator
   that reads the type, the manifest generator included. This is a change to the package that embeds, and
   Neemle.ApiLite binds the Neemle.JsonLite emitter and no other peer's today.
3. **Declare the members in source.** Write the properties in the type's own source, or commit the peer's output as a
   source file. Nothing is generated for them, so nothing can be missed.

A peer that can neither run a step before the compiler nor be embedded needs pre-compile mode (above). In the default
mode the choices for it are route 3 or a type the ApiLite generators do not read.

## APILITE031

`APILITE031` is a warning for a member that was missed. It works from a manifest the ApiLite generators write.

**The manifest.** `ApiLite.SeenMembers.g.cs` holds only assembly metadata, no type. For every source type of the body
graph (every codec root, every MCP body shape, and every source type either reaches, each base type as its own entry)
it writes one `AssemblyMetadata` entry whose key is `Neemle.ApiLite.SeenMembers.v1:<metadata name>`, for example
`Neemle.ApiLite.SeenMembers.v1:Wire.Body`, and whose value is the ordinal, comma-separated names of the properties the
codec writes: the type's own public instance properties that have a public getter and no index parameter, minus those
ignored `Always` (a property skipped only under a condition, such as `WhenWritingNull`, stays listed). The roots
include the types named by the configured `JsonLiteRootAttributes`. A second entry,
`Neemle.ApiLite.SeenMembers.v1:#ignore`, holds the effective ignore attribute names in the order the codec reads them:
Neemle.JsonLite's own `JsonLiteIgnore`, `JsonIgnore`, the names in `JsonLiteIgnoreAttributes`, then `WireIgnore`. A
compilation with an empty graph gets no file. The file does not depend on `ApiLiteJson`. For every such type there is
also one entry `Neemle.ApiLite.SeenBases.v1:<metadata name>` (a prefix of its own, so a reader of the member lists
sees the entries it always saw) whose value is the metadata name of the type's base type, empty when it has none or its
base is `System.Object`: a peer can give a type a base (a partial declaration with a base list), which adds the base's
properties to the type's wire shape without adding an own property name.

**The analyzer.** It runs on the final compilation, with the members the peers have added. For each type the manifest
names, it lists the properties the compiled type has by the same rule that wrote the list, and reports the names the
manifest's list lacks:

- once per type, naming every missing property, at the author's declaration: of a partial type, the declaration whose
  tree comes first in the compilation (the compiler appends the files a generator adds after the source files, so
  that is the author's);
- also for a type whose base is not the one the manifest recorded: it names the properties of the part of the new base
  chain that the recorded chain (the recorded base and the bases the manifest records for it) did not hold, wherever
  they are declared, as one report with the type's own missing properties. A manifest with no base entry for a type
  (one written before the entries existed) says nothing about its base. An interface a peer adds, and a base that
  declares only the names the type already has, add no wire member and are not reported;
- as a Warning of category `ApiLite`. A `#pragma warning disable APILITE031` before the declaration and an
  `.editorconfig` entry `dotnet_diagnostic.APILITE031.severity = none` suppress it, and `error` makes it fail the
  build. Suppressing it does not make the member visible: the codec, the schemas and the validator still leave it out;
- never for a member ignored `Always` by `[JsonIgnore]`, `[WireIgnore]` or a configured ignore attribute: the codec
  leaves such a member out by design, so it is no miss.

It is silent when there is no manifest, which is the case for an assembly the ApiLite generators did not run in
(`ApiLiteRuntimeOnly`, or a project that only references one that uses the package); when the compilation has neither
an `[ApiController]` nor an `[McpTool]` type to read (it does not reference the ApiLite runtime), whatever its
manifest says; and when the manifest has no `#ignore` entry or states an entry twice with two values.

The message names the missing members and points here. The way out is `ApiLitePreCompile=true`, or route 1, 2 or 3.
Under pre-compile the diagnostic no longer fires for a member the runner read; it still reports what only the
compiler's own run holds.

## Limits

Each of these is a stated limit, pinned by a test of the analyzer or of the body graph, and not a defect to find.
They are limits of the default mode and of reading off; under pre-compile the runner reads another generator's
attributes, rules, `[Check]` methods and types as source:

- A peer that adds only an attribute to an existing member, or only a constructor, adds no property name, so it is
  not detected, as long as the attribute leaves the set of listed properties as it was. The attribute limit is pinned
  today for a type-level attribute (C# 12); a peer that adds an attribute to a property needs partial properties
  (C# 13).
- A validation attribute that a peer adds to an existing member is such an attribute: `APILITE031` does not fire, and
  neither the validator nor a published schema has the rule. The rules of a property that a peer adds are not read
  either; `APILITE031` reports the property.
- A `[Check]` method and the type of a `[Valid]` member have to be declared in source with their rules, since a peer's
  output is not there when the ApiLite generators read: a method only a peer declares is `APILITE044`, and a `[Valid]`
  member whose type has no rule in source is `APILITE042`.
- A type a peer defines as a whole is in no manifest, because the ApiLite generators never saw it: it is not reported.
- A type of a referenced assembly has no manifest entry, so it is never reported, and its own properties are not
  followed (its type arguments are). The same holds for a type of the compilation's own source that nothing above
  reaches.
- A member ignored `Always` is excluded by design, as above. A member whose ignore condition is a constant only a peer
  defines counts as ignored in the manifest, because the ApiLite generators could not resolve it; it is reported once
  the final symbols resolve the condition to a value that keeps the member on the wire. The report is true: the
  generated codec omitted the member.
- What is reached from a root is a structural walk, tested against the codec's registrations: the type of a public
  instance property, a base type with the properties it declares, the element of an array or a collection, the value of
  a `Dictionary`, an `IDictionary` or an `IReadOnlyDictionary`, the underlying type of a `Nullable<T>`, an
  `Optional<T>` or another adapter, and the type arguments of a closed generic. Dictionary keys are not walked: the
  codec accepts string keys only. A private or static property is not reached.
- The body graph is a superset of what the codec registers: it does not apply ignore attributes to decide what a type
  reaches, so a type reached only through an ignored member is still in the manifest. This is the safe direction.
- The MCP arm: a peer-added public property of an MCP body shape is reported, and it is never an argument of the
  tool, because the tool's arguments are the shape's constructor parameters.

A change of the Neemle.JsonLite emitter version can change what the codec registers: run `BodyGraphReachabilityTests`,
which compares the graph with the codec plan, before releasing it.

## JSON mode and build mode

| Mode | The manifest | The diagnostic |
| --- | --- | --- |
| default (`ApiLiteJson=jsonlite`, generators in the compiler) | written | reported |
| `ApiLiteJson=stj` | the same file, byte for byte | reported, once, with the same message |
| `ApiLitePreCompile=true` | written by the runner, with the members the other generators added | reported only for what the runner did not read: the analyzer stays loaded and compares the manifest with the final symbols |
| `ApiLiteRuntimeOnly=true`, or a project that gets the package through another project (`ApiLitePreCompile` not set) | none: no generators run | none: the analyzer is not loaded |

With `ApiLitePreCompile=true` the runner is given the `JsonLite*` build properties the compiler would read
(`JsonLiteRootAttributes`, `JsonLiteIgnoreAttributes` and the others of [build properties](build-properties.md)), so the
roots and the ignore names of the manifest are the same as in the compiler. The pre-compile row is a statement of this
version's targets (`assets/Neemle.ApiLite.targets`), not of a check that the diagnostic fires in that mode.
