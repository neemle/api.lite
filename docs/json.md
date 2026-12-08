# JSON

The generated code reads and writes JSON only at the API boundary: the request body of a REST action, the `T` of an
action returning `Task<Outcome<T>>`, and the structured result of an `[McpEnvelope]` MCP tool. Since 0.1.0-pre.6 it does
so through codecs the generator writes at build time with the embedded
[json.lite](https://github.com/neemle/json.lite) emitter, so the application declares no JSON context and lists no type.

## What gets a codec

The generator plans one codec class per assembly (`ApiLite.JsonCodecs.g.cs`). Its roots are:

- every request-body parameter of an action (`[Get]`, `[Post]`, `[Put]`, `[Delete]`);
- the `T` of every action returning `Task<Outcome<T>>` (with the `ApiLiteOutcome` binding, its `T`);
- every type carrying `[McpEnvelope]`;
- the `T` of every `JsonLiteResult<T>` the assembly's source writes (`new JsonLiteResult<T>(value, status)`, or a
  target-typed `new(value, status)`), so an action or helper answering with a status of its own needs no further root;
- every type carrying `[Neemle.JsonLite.JsonLiteRoot]` (or the type its argument names), every type named by
  `[assembly: Neemle.JsonLite.JsonLiteRoot(typeof(T))]`, and the carriers of the attributes listed in the
  `JsonLiteRootAttributes` build property. Put `[JsonLiteRoot]` on a type that crosses a JSON boundary nothing above
  reaches, for example one only handed to `JsonCodec<T>.Serialize`.

Every data member reachable from a root gets a reader and a writer too. A shape json.lite does not support is reported
with its `JSONLITE` diagnostic at build time.

## What it does

- **Request body.** The body is read whole and decoded with the codec of its type. The checks around it are unchanged:
  a request without a JSON content type is answered `400 {"error":"request body must be JSON"}`, malformed JSON or a
  value of the wrong type `400 {"error":"invalid JSON body"}`, and a JSON `null` body
  `400 {"error":"request body required"}`. A UTF-8 byte order mark is skipped.
- **OK value.** `Outcome<T>.Ok` is answered `200` and `Outcome<T>.Created` `201`, both with the value as the body, by
  `JsonLiteResult<T>` with `application/json; charset=utf-8`. The status is the outcome's `OkStatusCode`; an outcome type
  bound with `ApiLiteOutcome` that has no such property is answered `200`.
- **Any other status with a body.** An action returning `IResult` answers `new JsonLiteResult<T>(value, statusCode)`, for
  a `409` that carries a document, a `423`, a `502` and so on. `new JsonLiteResult<T>(value)` leaves the status alone,
  as `Results.Json` does without one.
- **MCP envelope.** The structured content of an `[McpEnvelope]` tool is the codec's output. `[McpTool]` no longer needs
  `Serialized = typeof(...)`; on this path the argument is ignored.
- **Typed structured writer.** A tool whose OK value is not an envelope can name a `Structured` method on its `View`
  that returns a record. The wrapper writes that record with its codec, so the application builds the structuredContent
  from typed values only; returning null leaves it out. The return type is a codec root of the assembly that hosts the
  tools.

The reader follows System.Text.Json's defaults: member names are matched case-sensitively, an unknown member is skipped,
a repeated member takes the last value, comments and trailing commas are refused, and a number is read only from a JSON
number. The writer uses the default encoder, so the bytes match what a System.Text.Json context with camelCase names
writes for the same value. An `object` member is read as a `JsonElement` and written by what it holds.

## The value types of this package

`Clearable<T>`, `StrictNumeric<T>`, `Optional<T>`, `ConfiguredFieldMap` and `FieldObjectValue` are read and written by adapters in
`Neemle.ApiLite.JsonLiteAdapters`:

| Type | Read | Written |
| --- | --- | --- |
| `Clearable<T>` | absent or `null`: unchanged; `""`: cleared; a value, also spelt as a string (`"5"`) | unchanged `null`, cleared `""`, a value as itself |
| `StrictNumeric<T>` | as `Clearable<T>`, but a value must be a JSON number | the same |
| `Optional<T>` | absent: `IsPresent` false; `null`: present with a null value; a value of `T`: present with it | its value, or `null`; with `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]` an absent one is left out |
| `McpFragmentValue<T>` | as `T` | as the `T` it holds |
| `ConfiguredFieldMap` | an object of scalars, flat string arrays or objects of scalars, refused as the MCP binder refuses | keys in ordinal order |
| `FieldObjectValue` | an object of scalars, each member once | members in ordinal order |

A member that must be written in three states, left out, `null` or a value, is an `Optional<T>` carrying
`[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]`: `Optional<T>.Absent` is its default and is left out,
`Optional<T>.Of(null)` is written `null`, and `Optional<T>.Of(value)` is written as the value. System.Text.Json applies
the same condition the same way, so a context path with a converter for `Optional<T>` writes the same bytes.

## One emitter per assembly

The `Neemle.JsonLite` package is a declared dependency of `Neemle.ApiLite` and arrives with it: its runtime
(`JsonCodec<T>`) and its analyzers, among them the emitter the generator binds to. `Neemle.ApiLite`'s build files set
`JsonLiteEmbedded=true` wherever the api.lite generator runs, so json.lite's own generator emits nothing there. With
`ApiLiteRuntimeOnly=true` it is not set, and json.lite's generator serves that project on its own.

Both packages emit through `Neemle.CSharpComposer` and must pin the same version of it; `scripts/PackCheck` refuses a
`Neemle.JsonLite` package that pins another.

## The System.Text.Json path

`ApiLiteJson=stj` keeps the path of 0.1.0-pre.5 for one release, so a consumer can build the same sources both ways and
compare the answers: bodies are read with `ReadFromJsonAsync` and the context's `Default.<T>`, `Outcome<T>` values are
answered with `Results.Json` (with the outcome's `OkStatusCode` where it has one), an `[McpTool]` must name its context with `Serialized`, and `APILITE001` and `APILITE005`
apply. No codec is emitted on that path. It will be removed once consumers have switched.

## Declaring the MCP surface with typed values

A host writes no JSON for its MCP tools. The library types below carry what the structured channel has to say:

- **Leaving a member out.** `[WireIgnore(Condition = WireIgnoreCondition.WhenWritingNull)]` leaves a member out while it is
  null, `WhenWritingDefault` while it holds its default, and a bare `[WireIgnore]` always. The codecs honour it exactly as
  System.Text.Json's `JsonIgnore`, and an `[McpEnvelope]` outputSchema lists such a member as not required (or not at
  all, for `Always`). Key absent, `null` and a value are then three different statements: an `Optional<T>` member with
  `WhenWritingDefault` writes all three.
- **A long text body.** `McpBodyPreview.Carried(value, cap)` carries the body's characters, cut at the same cap the prose
  rendering applies (`int.MaxValue` for the whole body), with `present`, the true `length`, `presentInText: true` and
  `truncatedInText`. `McpBodyPreview.Announced(value)` names the body's presence and length and leaves the `text` key out.
  `text` is written if and only if the body is carried, and is null there if and only if the body is unset.
- **A retry receipt.** A write that took a retry key returns `McpIdempotentReceipt.For(keyed, entityType, id, replayed)`
  from its `Structured` method; for a write without a key it is null, and the tool carries no structuredContent.
- **A member the envelope schema states loosely.** `McpFragmentValue<T>` is written as its `T` while its outputSchema node
  is the `[McpSchemaFragment]` on the property, for a value whose published schema is deliberately looser than its type.
- **A record the envelope reaches from more than one place.** The outputSchema repeated a record in full at each place
  that used it, so a graph of records reached twice over several levels grew exponentially with its depth (seven such
  records 9,044 characters, eleven 145,364). A record that two or more places reach and that holds another such record
  is now written once under `$defs` of the schema, and each place says `"$ref": "#/$defs/<key>"` beside its own `type`
  (`"object"`, or `["object","null"]` where the member is nullable) and its description if it has one; the definition
  states `required` and `properties` and no `type`. The key is derived from the record's name (its C# display name,
  with every character outside `A-Za-z0-9._` written as `_`, so `Probe.Box<int>` is `Probe.Box_int_`; two records that
  give the same key get `_2`, `_3` in the order the schema is written, which can swap between them when the members of
  the envelope are reordered), and closed generics that differ in the nullability of a type argument
  (`Box<Addr?>`, `Box<Addr>`) are two records. The schema is no longer exponential: its size is bounded by the places
  that reach a record times the records, because a record that holds no record of that kind stays in place at each of
  its places, and so does a record one place reaches, so a schema without a record that holds a shared record is
  byte-identical to what it was. **Consumer impact:** for an envelope that has such a record the published bytes
  change, and a client that reads the schema without resolving `$ref` finds a reference where it found the members.
  That is a BREAKING-class change for such a client, and a client that resolves references (any JSON Schema 2020-12
  reader) sees the same shape as before.
  An envelope is refused, with an error that names the type, when a record holds itself with a growing type argument
  (`Box<T>` holding `Box<List<T>>`, which has no end) or when a path of records is more than 64 deep (the envelope
  itself counts, so 63 nested records are described and the 65th record on the path is refused).
- **Requests and arguments.** `McpJsonRpc.ServeAsync(ctx, request => ...)` and `McpJsonRpc.Route(request, ..., call => ...)`
  hand the host an `McpRequest` and, for `tools/call`, an `McpToolCall` with its `McpArguments`. A host checks the
  arguments with `McpArguments.Names` and `McpArguments.String(name)`, with the `McpArguments` overloads of
  `McpToolIndex` and `McpMarkupLeakGate`, and dispatches them with the generated `GeneratedToolCall`.

## Any JSON value

`Neemle.JsonLite.JsonLiteValue` holds JSON of any shape. As a REST body or a member of one it is read whole and published
as the empty schema; as an MCP argument it is declared `any`, published with its description and no `type`, and every
JSON kind is accepted (absent and `null` read as absent, as for every other argument); as an `Outcome<T>` value or an
`[McpEnvelope]` member it is written back as it was read, and the outputSchema node carries only its description. The
demo's `items.inspect` shows all three.

An `[McpEnvelope]` member of type `JsonLiteValue` may carry an `[McpSchemaFragment]` narrowing it to the shapes it can
take (for example `{"type":["object","string","null"]}`); the fragment is published verbatim, as for any member whose
shape the generator cannot know.

Where a member carries more than one ignore or name attribute, json.lite's own (`JsonLiteIgnore`, `JsonLiteName`) wins,
then System.Text.Json's, then `WireIgnore`; the codecs and the `[McpEnvelope]` outputSchema read them in that order. The
ignore attributes are the ones the build configures (the `JsonLiteIgnoreAttributes` property, after json.lite's own and
System.Text.Json's, before `WireIgnore`), for the outputSchema as for the codecs on the `jsonlite` path (under
`ApiLiteJson=stj` the outputSchema keeps the three default names), and an ignore attribute's condition is
read by the name of the enum field it stands for (`Always`, `WhenWritingNull`, `WhenWritingDefault`, `Never`), so an
attribute of your own whose enum numbers them differently is read as the codec reads it. The member names of an
outputSchema are still the camel-cased property name or the name an attribute gives (`JsonPropertyName`,
`JsonLiteName`); the `JsonLiteNaming` and `JsonLiteNameAttributes` build properties do not reach it.

Since json.lite 0.1.1 a property that overrides another is read through its declarations, the override first: the first
declaration that carries an ignore attribute decides, so an override with no attribute of its own is left out when the
base is `Always`, and `Never` on the override keeps the member. A condition the generator cannot read (a `null`, an
array, a value that is none of the enum's fields) is reported as `JSONLITE004`, which is an error, and does not decide:
the search goes on through the overridden declarations, and the member is kept only when no declaration decides.
Every other attribute, the name of the member among them (`JsonPropertyName`, `JsonLiteName`), is read from the
declaration the override chain starts at, so an override that carries a name of its own is written under the name of its
root, and the outputSchema lists that name. Under `ApiLiteJson=stj` the serializer is System.Text.Json's, which reads
the attributes of the declaration a property is: an override with no ignore attribute of its own is written even when
the member it overrides is ignored, a name on the override is the member's name, and the outputSchema and the manifest
of seen members follow that.
An attribute name is matched by its metadata name, so a type in a namespace written with a keyword (`event`) is named
`event.Holder`, not `@event.Holder`. The generated C# is laid out by Neemle.CSharpComposer 0.7.1: calls that pass 120
columns have one argument per line and redundant parentheses are dropped; a test that looks for a generated statement
compares it with the layout around punctuation taken out.

## JSON the application exchanges itself

Outside a generated endpoint an application still meets JSON at an HTTP boundary: a token or header that carries a JSON
document, a response it reads back from another server, an answer it writes before the request reaches an endpoint.
These members keep it holding typed values, through the codec of `T` (which must be a codec root, see above):

- `JsonLiteHttp.ToJson(value)` and `JsonLiteHttp.ToUtf8Json(value)` write a value; `JsonLiteHttp.FromJson<T>(text)` reads
  one and throws `JsonException` on malformed input; `JsonLiteHttp.TryFromJson<T>(text, out value)` answers false for
  null, blank or malformed text.
- `new JsonLiteResult<T>(value).ExecuteAsync(ctx)` writes a typed body from middleware or an exception handler, with
  `application/json; charset=utf-8` and the status already set on the response.
- `McpRpcId.Recover(body, scalarOnly)` finds the JSON-RPC id of an MCP request body held as bytes, for a refusal written
  before the MCP host runs; null when the body is malformed or carries no such id.
- `McpProse.Quoted(token)` quotes a token for the prose channel as a JSON string literal with relaxed escaping.
