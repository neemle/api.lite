# Dynamic fields

Some models are not fixed at build time: an application lets its users define extra fields (a "color" on an item, a
"due date" on a task), and the API has to accept and return values for fields that did not exist when it was compiled.
The generators run at build time, so they cannot list those fields. What they can do is declare **one container** for
them: a string-keyed map whose keys the application decides while it runs. `[McpConfiguredMap]` marks that container.

Chapters 7 and 8 of the [demo](../demo/README.md) show the whole round trip: `demo/Fields.cs` and `NewItem` in
`demo/Items.cs`.

## Declare it

Mark one property of a request-body record. The property is a string-keyed map of scalars, and it is nullable when the
record is also an MCP tool's body:

```csharp
public sealed record NewItem(
    string Name,
    int Quantity,
    [property: McpConfiguredMap] IReadOnlyDictionary<string, object?>? Fields = null);
```

The map's value type is `object` or a scalar type (string, a number, bool). Two options widen what a value may be:

| Option | A value may also be |
| --- | --- |
| `AllowsStringArrayValues = true` | a flat array of strings (the map's value type may then be a string array) |
| `AllowsObjectValues = true` | an object whose members are scalars |

## What is generated

**OpenAPI.** In the body's component schema, the marked property is an object whose `additionalProperties` are the
admitted value types (`["string","number","boolean","null"]` by default), with a fixed description saying the keys
are configured at run time and are not listed in this document. `ApiLite.OpenApi.g.cs` also writes
`<Assembly>OpenApi.ConfiguredMaps`: one `{"schema", "container", "pointer"}` entry per marked property, where `pointer`
is the JSON pointer of the container node (for the demo, `/components/schemas/NewItem/properties/fields`). `GET
/openapi.json` serves the container as declared; an application that wants a document listing its own keys splices them
in at that pointer.

**MCP argument schema.** The marked member of an `[McpTool]` action's body is one argument (`fields`), optional, with
the same container node in `tools/list`. An `[McpEnvelope]` result type with a marked property gets the same node in
the tool's `outputSchema`.

**MCP argument check.** Before the tool is dispatched, `McpToolIndex.ValidateValues` (which `McpHost` runs) refuses a
value of a kind the container does not admit; the generated binding (`McpArgs.TryScalarMap`, or `McpArgs.TryConfiguredMap`
when an option is set) refuses the same and also a duplicated key and an argument that is not an object. Either way the
tool answers with an error and the action is not called. The demo's chapter 8 sends `{"color": ["red"]}` and gets
`Tool 'items.create': Non-scalar map value: 'fields.color' is an array. ...`. Admitted values
arrive as a `ConfiguredFieldMap`: `string`, `double`, `bool` or `null`, and `NumberTokenOf(key)` keeps the number
exactly as it was written on the wire.

**Writing a map back.** A response member typed `ConfiguredFieldMap` is written with its keys in ordinal order. A map the
server builds itself (from its own store) becomes one with `ConfiguredFieldMap.From(dictionary)`; it carries no number
tokens, and a map that already is a `ConfiguredFieldMap` is returned as it is.

**REST.** The endpoint reads the body with the generated JSON codec, which reads an `object` value as `JsonElement`, so the values arrive as `JsonElement`. No
value check is generated on this surface: the application's own check (below) is what refuses a wrong value over HTTP.

## The runtime lookup seam

The library has no field registry and no interface for one: which keys exist, and the type of each, is the
application's data. The application provides three things, and the demo shows each in `demo/Fields.cs`:

1. **A registry.** The demo keeps definitions in memory (`FieldRegistry`, `POST /api/v1/fields`); a real application
   reads its own tables, per tenant or per entity type.
2. **The check.** The action holds the map against the registry and refuses an undeclared key or a value of the wrong
   type with `Outcome.Invalid`. That one refusal answers `400 {"error": "..."}` on REST and a tool error on MCP. The
   check normalizes both forms the values arrive in (`JsonElement` from REST, scalars from MCP).
3. **A way to learn the keys.** Neither generated document lists them, so the application publishes them itself: the
   demo has `GET /api/v1/fields` and the MCP tool `fields.list`.

## Limits

- **APILITE017** (OpenAPI walk), and **APILITE007** for the same declaration on an MCP tool: the marker is on a
  property that is not a string-keyed map; the map's values are not scalars (or not a flat string array, when
  `AllowsStringArrayValues` opts in); the property also carries `[McpSchemaProse]` or `[McpSchemaFragment]`, which
  would state a second description for the same schema node; or the container sits below the top level of a body
  type, where the OpenAPI walk does not descend. Every walk asks the same questions, so a declaration refused on one
  surface is refused on all of them.
- **APILITE007** also refuses, on an MCP tool's body, a marked member that is not nullable (a caller that sets no field
  sends nothing) and a marked member that also carries `[ApiParam]` (the marker already publishes the description).
- Nested body types are checked only when they are declared in source: a marked container inside a type from a
  referenced assembly is not seen.
- The description published for the container is a neutral sentence of the library followed by a sentence on the
  value types. An application states its own first sentence in assembly metadata, `Neemle.ApiLite.McpMapProse` and
  `Neemle.ApiLite.OpenApiMapProse` (see [build properties](build-properties.md#route-tokens)), for example to name where
  a caller reads the keys.
- `GET /openapi.json` and `tools/list` are built once at start-up and never list a key. A per-tenant expanded document
  is the application's to serve: `OpenApiDocument.ConfiguredMapPoints` reads the `ConfiguredMaps` fragments,
  `OpenApiDocument.ExpandConfiguredMaps` writes each container as a `ConfiguredMapExpansion` (a description and one
  titled `anyOf` branch per `ConfiguredMapVariant`, whose `ConfiguredMapKey`s carry their schema members, description
  and requiredness) and keeps every other byte of the fragments, and `OpenApiDocument.Compose` wraps paths and schemas
  in the document with the `OpenApiInfo` and security schemes the application states. The demo serves one at
  `/openapi-fields.json` (`FieldsOpenApi` in `demo/Fields.cs`). An action that reads its own body, so that the document
  states no request body for it, reads the container with `ConfiguredMapBody.ReadAsync`, which admits it as the MCP
  binder does and tells an unreadable body, a non-object, an absent container and a refused one apart, so the action
  answers each in its own words.
