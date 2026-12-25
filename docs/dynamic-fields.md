# Dynamic fields

Some models are not fixed at build time: an application lets its users define extra fields (a "color" on an item, a
"due date" on a task), and the API has to accept and return values for fields that did not exist when it was compiled.
The generators run at build time, so they cannot list those fields. What they can do is declare **one container** for
them: a string-keyed map whose keys the application decides while it runs. `[McpConfiguredMap]` marks that container.

Chapters 7 and 8 of the [demo](../demo/README.md) show the whole round trip: `demo/Fields.cs` and `NewItem` in
`demo/Items.cs`.

## Declare it

The blocks of this page are lines of `demo/Items.cs`, a file that opens with `using Neemle.ApiLite;` and
`using Neemle.JsonLite;`, in the namespace `ApiLiteDemo`; `IReadOnlyDictionary` and `Dictionary` come from the implicit
usings of the web SDK. The first block is abridged: it is the demo's record without the `[property: ApiParam(...)]`
hints, which the first block of "A complete example" below shows.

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
`Tool 'items.create': Non-scalar map value: 'fields.color' is an array.`. Admitted values
arrive as a `ConfiguredFieldMap`: `string`, `double`, `bool` or `null`, and `NumberTokenOf(key)` keeps the number
exactly as it was written on the wire.

**Writing a map back.** A response member typed `ConfiguredFieldMap` is written with its keys in ordinal order. A map the
server builds itself (from its own store) becomes one with `ConfiguredFieldMap.From(dictionary)`; it carries no number
tokens, and a map that already is a `ConfiguredFieldMap` is returned as it is.

**REST.** The endpoint reads the body with the generated JSON codec, which reads an `object` value as `JsonElement`, so
the values arrive as `JsonElement`. Before the action runs, the endpoint holds the container against the kinds it
admits, as the MCP argument check does (`McpArgumentValidation.ConfiguredMapBody`, called from the generated endpoint)
and answers a value it does not admit `400`. The check covers a container the body type inherits, one in a nullable
struct body and a member typed `ConfiguredFieldMap`. Whether a key is defined and whether its value has the defined type
is the application's own check (below).

## The runtime lookup seam

The library has no field registry and no interface for one: which keys exist, and the type of each, is the
application's data. The application provides three things, and the demo shows each in `demo/Fields.cs`:

1. **A registry.** The demo keeps definitions in memory (`FieldRegistry`, `POST /api/v1/fields`); a real application
   reads its own tables, per customer or per entity type.
2. **The check.** The action holds the map against the registry and refuses an undeclared key or a value of the wrong
   type with `Outcome.Invalid`. That one refusal answers `400 {"error": "..."}` on REST and a tool error on MCP. The
   check normalizes both forms the values arrive in (`JsonElement` from REST, scalars from MCP).
3. **A way to learn the keys.** Neither generated document lists them, so the application publishes them itself: the
   demo has `GET /api/v1/fields` and the MCP tool `fields.list`.

## A complete example: an API with validation

The demo's `items.create` is the whole pattern in one declaration, served over REST and over MCP. Every request below
is a string literal of `demo/DemoCheck.cs` (chapter 8, the line given), and every response or refusal is copied from
the line that `demo -- --check` printed in a real run, which defined the fields `color` (text) and `weight` (number)
first (chapter 7, `DemoCheck.cs:111-112`). The run is described under "Where the output comes from".

**1. The body record** (`demo/Items.cs:34-37`). One member is the configured map:

```csharp
public sealed record NewItem(
    [property: ApiParam("what the item is called")] string Name,
    [property: ApiParam("how many of it there are")] int Quantity,
    [property: McpConfiguredMap] IReadOnlyDictionary<string, object?>? Fields = null);
```

**2. The action** (`demo/Items.cs:86-90`). One declaration is a REST endpoint, `POST /api/v1/items`, and the MCP tool
`items.create`:

```csharp
[McpTool("items.create", Description = "Create an item.", Mask = "Item could not be created",
    View = typeof(ItemView))]
[Post("")]
public Task<Outcome<Item>> Create(NewItem body) =>
    Task.FromResult(Check(body, out var fields) ?? Outcome<Item>.Ok(store.Add(body, fields)));
```

**3. The check against the registry** (`demo/Items.cs:110-114` and `FieldRegistry.Check`, `demo/Fields.cs:51`). The
registry is the application's; the check returns an `Outcome` error for an undeclared key or a value of the wrong type,
which is `400 {"error": "..."}` on REST and a tool error on MCP:

```csharp
private Outcome<Item>? Check(NewItem body, out Dictionary<string, object> fields) =>
    registry.Check(body.Fields, out fields) is { } refused ? Outcome<Item>.Invalid(refused)
    : string.IsNullOrWhiteSpace(body.Name) ? Outcome<Item>.Invalid("name is required")
    : body.Quantity < 0 ? Outcome<Item>.Invalid("quantity must not be negative")
    : null;
```

**4. REST, request and answer.**

| Request body (`POST /api/v1/items`) | Source | Answer |
| --- | --- | --- |
| `{"name":"paint","quantity":2,"fields":{"color":"red","weight":1.5}}` | `DemoCheck.cs:146` | `200`; a `GET` of the item reads back `{"color":"red","weight":1.5}` |
| `{"name":"tape","quantity":1,"fields":{"size":"L"}}` | `DemoCheck.cs:151` | `400 {"error":"fields.size is not a defined field; defined: color, weight"}` |
| `{"name":"tape","quantity":1,"fields":{"weight":"heavy"}}` | `DemoCheck.cs:153` | `400 {"error":"fields.weight must be number"}` |
| `{"name":"tape","quantity":1,"fields":{"color":["red"]}}` | `DemoCheck.cs:157` | `400`, the error text starting `Non-scalar map value: 'fields.color' is an array.` |

The last refusal comes from the check the generated endpoint runs on the container, before the action; the two
refusals before it come from the application's check, inside the action.

**5. MCP, request and answer.** The request is the `arguments` member of a `tools/call` for `items.create`; the answer
is the tool result text as the check prints it (it shows no JSON-RPC envelope).

| `arguments` | Source | Tool result text |
| --- | --- | --- |
| `{"name":"rope","quantity":1,"fields":{"color":"blue"}}` | `DemoCheck.cs:150` | `rope x1 (bf8a43d5-d578-40c4-946a-903379d87aa3) color=blue` |
| `{"name":"tape","quantity":1,"fields":{"size":"L"}}` | `DemoCheck.cs:155` | tool error: `fields.size is not a defined field; defined: color, weight` |
| `{"name":"tape","quantity":1,"fields":{"color":["red"]}}` | `DemoCheck.cs:156` | tool error: `Tool 'items.create': Non-scalar map value: 'fields.color' is an array.` |

The two surfaces refuse the same requests with the same text; the tool error of the container check adds the tool's
name in front. A refused item is never stored: the check ends with
`nothing refused was stored`. The id in the first MCP row is the one that run generated; yours differs.

This example has no body type with validation attributes (`Neemle.ApiLite.Validation`); it shows the configured-map
check and the application's registry check, and claims nothing about the generated validators.

### Where the output comes from

The answers above are substrings of the output of `demo -- --check`, as the `integration` stage of
`docker/test/run.sh` ran it (step log `.dev-temp/test-results/integration/demo-check.log`) at commit `88a689e` of the
integration branch on 2026-12-04; the line is the chapter 8 line, "field values round-trip, and undeclared or ill-typed
values are refused on both surfaces". The run printed `demo ok`. The line does not print the request bodies, so they are
quoted from `demo/DemoCheck.cs`.

## Limits

- **APILITE017** (OpenAPI walk), and **APILITE007** for the same declaration on an MCP tool: the marker is on a
  property that is not a string-keyed map; the map's values are not scalars (or not a flat string array, when
  `AllowsStringArrayValues` opts in); the property also carries `[McpSchemaProse]` or `[McpSchemaFragment]`, which
  would state a second description for the same schema node; or the container sits below the top level of a body
  type: the OpenAPI document would declare it, but a request is checked for configured-map values on the members of the
  body type itself only. Every walk asks the same questions, so a declaration refused on one
  surface is refused on all of them.
- **APILITE007** also refuses, on an MCP tool's body, a marked member that is not nullable (a caller that sets no field
  sends nothing) and a marked member that also carries `[ApiParam]` (the marker already publishes the description).
- Nested body types are checked only when they are declared in source: a marked container inside a type from a
  referenced assembly is not seen, so it is not refused. The OpenAPI document declares it like a top-level one, with its
  injection point, and a request is not checked for its values. The walk goes as deep as the OpenAPI body walk
  describes, 64 levels and 2000 distinct types of one controller; a body deeper than that is `APILITE066`.
- The description published for the container is a neutral sentence of the library followed by a sentence on the value
  types. An application states its own first sentence in assembly metadata, `Neemle.ApiLite.McpMapProse` and
  `Neemle.ApiLite.OpenApiMapProse` (see [build properties](build-properties.md#configured-map-prose)), for example to
  name where a caller reads the keys.
- `GET /openapi.json` and `tools/list` never list a key. A document expanded for each
  customer is the application's to serve: `OpenApiDocument.ConfiguredMapPoints` reads the `ConfiguredMaps` fragments,
  `OpenApiDocument.ExpandConfiguredMaps` writes each container as a `ConfiguredMapExpansion` (a description and one
  titled `anyOf` branch per `ConfiguredMapVariant`, whose `ConfiguredMapKey`s carry their schema members, description
  and requiredness) and keeps every other byte of the fragments, and `OpenApiDocument.Compose` wraps paths and schemas
  in the document with the `OpenApiInfo` and security schemes the application states. The demo serves one at
  `/openapi-fields.json` (`FieldsOpenApi` in `demo/Fields.cs`). An action that reads its own body, so that the document
  states no request body for it, reads the container with `ConfiguredMapBody.ReadAsync`, which admits it as the MCP
  binder does and tells an unreadable body, a non-object, an absent container and a refused one apart, so the action
  answers each in its own words. It reads the body in the declared charset. A charset it cannot read, and a member sent
  twice, make the body unreadable; a key sent twice inside the container is refused instead, with the binder's sentence.
