# Changelog

## Unreleased

- Under `ApiLitePreCompile=true` the runner runs the project's other generators, and the ApiLite generators read the
  values and members they add: `[ApiParam]` arguments, constructor defaults, enum values, attribute names, schema
  constants and body members. Their output is read only. The runner is given the SDK's compiler. New property
  `ApiLitePreCompileReadPeers` (default `true`; `false` turns it off) and new warnings `PRECOMPILE010`,
  `PRECOMPILE011` and `PRECOMPILE012`. With a generator that contributes, pre-compile output differs from in-compiler
  output. Every pre-compile build takes longer. The default mode is unchanged and does not read other generators
  (docs/peer-generators.md).
- `ApiLitePreCompile=true` with `ApiLiteJson=stj` and `PublishAot` builds (it failed with `CS9144`).
- `ApiLitePreCompile=true` builds on Windows (it failed with `PRECOMPILE006`), with `dotnet build` and with Visual
  Studio's MSBuild, where the runner takes the .NET SDK's compiler.

## 0.1.0-pre.12

- Neemle.JsonLite 0.1.0-pre.6 (the package-icon build of 0.1.0-pre.5 under a version of its own; the library is unchanged).
- `OpenApiDocument`: `Compose` (an `OpenApiInfo` and the security schemes around merged paths and schemas), `Merge`,
  `ConfiguredMapPoints` (the `ConfiguredMaps` fragments read) and `ExpandConfiguredMaps`, which writes each configured-map
  container as a `ConfiguredMapExpansion` of titled `ConfiguredMapVariant`s and keeps every other byte of the fragments.
  The demo serves its expanded document at `/openapi-fields.json`.
- `ConfiguredMapBody.ReadAsync`: a configured-map container read from a body by an action that reads its own body (so
  the OpenAPI document states none), admitted as the MCP binder admits it, with a status per outcome (`Supplied`,
  `Absent`, `Unreadable`, `NotAnObject`, `Refused`) so the action answers each in its own words.
- `JsonLiteHttp.ToJson`, `ToUtf8Json`, `FromJson` and `TryFromJson`: typed JSON text for a token, a header or an
  outbound body, through the codec of `T`.
- `McpRpcId.Recover`: the JSON-RPC id of an MCP body held as bytes, for a refusal written before the MCP host runs.
- `McpProse.Quoted`: a token quoted for MCP prose as a JSON string literal with relaxed escaping.
- An `[McpEnvelope]` member of type `JsonLiteValue` may carry an `[McpSchemaFragment]`; until now the fragment was
  refused because the empty schema can be derived for it.

## 0.1.0-pre.11

- Neemle.JsonLite 0.1.0-pre.5. Its own attributes (`JsonLiteName`, `JsonLiteIgnore` and the rest) are honoured by the
  codecs and, for names and ignores, by the `[McpEnvelope]` outputSchema, in the codec's precedence: json.lite's attribute,
  then System.Text.Json's, then `WireIgnore`. `WireIgnore` therefore ranks below `JsonLiteIgnore` and `JsonIgnore` on one
  member.
- `JsonLiteValue` crosses both surfaces as any JSON: a REST body or body member (the empty schema in OpenAPI), an MCP
  argument (declared type `any`, published with its description and no type, every JSON kind accepted; absent and JSON
  null both read as absent, through `McpArgs.ValueN`), an `Outcome<T>` value, and an `[McpEnvelope]` member, whose
  outputSchema node carries only its description. A value is written back as it was read, number text included.

## 0.1.0-pre.10

- A `Structured` method named by `[McpTool]` may return a class or record instead of a string of JSON: the generated
  wrapper writes it with the codec the generator emits for it (`McpStructured.Json`), the type is rooted on its own, and
  a null return leaves the structuredContent out. A value type or void is refused with `APILITE007`, and so is a typed
  one with `ApiLiteJson=stj`. A method returning `string` is written as before.
- `McpIdempotentReceipt` is the structuredContent of a write that took a retry key (`schemaVersion`, `type`
  `idempotent_write`, `entityType`, `id`, `replayed`); `McpIdempotentReceipt.For` answers null for a write without one.
- `McpBodyPreview` states one long text body the way its prose treats it: `Carried(value, cap)` (whole, or cut at the
  prose cap with `truncatedInText`) or `Announced(value)` (presence and length, the `text` key left out).
- `[WireIgnore(Condition = WireIgnoreCondition.WhenWritingNull)]` and its other conditions leave a member out of the JSON
  the codecs write and out of the `required` list of an `[McpEnvelope]` outputSchema, as System.Text.Json's
  `JsonIgnore` does, so a consumer declares key-absent and null without naming System.Text.Json.
- `McpFragmentValue<T>` is an `[McpEnvelope]` member whose outputSchema node is the `[McpSchemaFragment]` on it and whose
  value is written by the codec of `T`; without a fragment it is refused.
- `McpJsonRpc.ServeAsync` and `McpJsonRpc.Route` take a typed `McpRequest` and hand `tools/call` over as an
  `McpToolCall` (name and `McpArguments`), answering `-32602` themselves when no tool is named. `McpArguments` reads the
  argument names and string values; `McpToolIndex.ValidateShape`, `ValidateValues` and `McpMarkupLeakGate.Validate`
  accept it, and the generator emits `GeneratedToolCall`, the dispatcher taking it. A host that dispatches this way
  holds no JSON node.

## 0.1.0-pre.9

- Neemle.JsonLite 0.1.0-pre.4: a `DateOnly`, `TimeOnly` or `TimeSpan` member of a request body, an `Outcome<T>` value, an
  `[McpEnvelope]` or any other codec root is read and written as the string System.Text.Json reads and writes
  (`yyyy-MM-dd`, `HH:mm:ss[.fffffff]`, `[-][d.]hh:mm:ss[.fffffff]`), and a malformed one is answered 400 as on the
  System.Text.Json context path. With 0.1.0-pre.8 such a body was refused on the json.lite path.
