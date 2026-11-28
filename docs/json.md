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
- every type named by `[assembly: Neemle.JsonLite.JsonLiteRoot(typeof(T))]`, and the carriers of the attributes listed
  in the `JsonLiteRootAttributes` build property.

Every data member reachable from a root gets a reader and a writer too. A shape json.lite does not support is reported
with its `JSONLITE` diagnostic at build time.

## What it does

- **Request body.** The body is read whole and decoded with the codec of its type. The checks around it are unchanged:
  a request without a JSON content type is answered `400 {"error":"request body must be JSON"}`, malformed JSON or a
  value of the wrong type `400 {"error":"invalid JSON body"}`, and a JSON `null` body
  `400 {"error":"request body required"}`. A UTF-8 byte order mark is skipped.
- **OK value.** `Outcome<T>.Ok` is answered `200` by `JsonLiteResult<T>`, with `application/json; charset=utf-8`.
- **MCP envelope.** The structured content of an `[McpEnvelope]` tool is the codec's output. `[McpTool]` no longer needs
  `Serialized = typeof(...)`; on this path the argument is ignored.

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
| `Optional<T>` | absent: `IsPresent` false; `null`: present with a null value; a value of `T`: present with it | its value, or `null` |
| `ConfiguredFieldMap` | an object of scalars, flat string arrays or objects of scalars, refused as the MCP binder refuses | keys in ordinal order |
| `FieldObjectValue` | an object of scalars, each member once | members in ordinal order |

## One emitter per assembly

The `Neemle.JsonLite` package is a declared dependency of `Neemle.ApiLite` and arrives with it: its runtime
(`JsonCodec<T>`) and its analyzers, among them the emitter the generator binds to. `Neemle.ApiLite`'s build files set
`JsonLiteEmbedded=true` wherever the api.lite generator runs, so json.lite's own generator emits nothing there. With
`ApiLiteRuntimeOnly=true` it is not set, and json.lite's generator serves that project on its own.

Both packages emit through `Neemle.CSharpComposer` and must pin the same version of it; `scripts/PackCheck.cs` refuses a
`Neemle.JsonLite` package that pins another.

## The System.Text.Json path

`ApiLiteJson=stj` keeps the path of 0.1.0-pre.5 for one release, so a consumer can build the same sources both ways and
compare the answers: bodies are read with `ReadFromJsonAsync` and the context's `Default.<T>`, `Outcome<T>` values are
answered with `Results.Json`, an `[McpTool]` must name its context with `Serialized`, and `APILITE001` and `APILITE005`
apply. No codec is emitted on that path. It will be removed once consumers have switched.
