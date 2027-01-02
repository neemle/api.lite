# Concepts

## What the generators read

The generators read attributes from the runtime assembly (`Neemle.ApiLite.Runtime`, namespace `Neemle.ApiLite`; the five
assembly declarations `ApiLiteModel`, `ApiLiteGate`, `ApiLiteFacts`, `ApiLiteDenialAudit` and `ApiLiteWriteAudit` are in
`Neemle.ApiLite.Declarations`, the validation attributes in `Neemle.ApiLite.Validation`, and the package adds no
implicit using):

| Attribute | On | Meaning |
| --- | --- | --- |
| `[ApiController(prefix)]` | class | the class is a controller. A `prefix`, or `Versioned = true`, puts it in the route-prefix model, and `SkipResourceGates = true` turns the model gates off for its REST routes, and on MCP removes the default question of its tools: both are explained in [Routes, models and gates](#routes-models-and-gates). |
| `[ApiRoutePrefix(prefix)]` | assembly | the global prefix the route-prefix model puts before a controller's prefix; `/api/v1` when the assembly declares none. |
| `[assembly: ApiLiteModel(token, idType, typeof(Service), ...)]` | assembly | declares a model: the route token and the `[McpAccess]` `Model` that name it, its id type and the host service whose methods (`Reach`, `Parent` with `ParentOf`, `Permission`, `Resolve`) answer the questions about it. |
| `[assembly: ApiLiteGate(typeof(Attribute), Model, Method)]` | assembly | declares the gate attribute class of the host and the method of the model's service that answers it. |
| `[assembly: ApiLiteFacts(typeof(Facts))]` | assembly | the host's per-request facts type: the generated code writes the ids it asked about into its members before the admission stage runs. |
| `[assembly: ApiLiteDenialAudit(typeof(Service), nameof(Method))]` | assembly | the host method that files the row of a refused permission, and is handed the refusals the library decides itself (**Refusals the library decides** below). |
| `[assembly: ApiLiteWriteAudit(typeof(Service), nameof(Method))]` | assembly | the host method that records the success of an `[McpTool]` write that names `Audit`. |
| `[Get(route)]`, `[Post(route)]`, `[Put(route)]`, `[Delete(route)]` | method | the method is an action answering that verb on `route` (joined to the controller's prefix in the route-prefix model, used as written otherwise). |
| `[ApiParam(description)]` | parameter or property | on an action parameter: publishes a description and, optionally, constraints (`Values`, `MinLength`, `MaxLength`, `Minimum`, `Maximum`, `Format`, ...) in OpenAPI and enforces them in the endpoint and in the MCP tool of the same method. On a property of a body record: the description of that member's MCP argument, published in `tools/list` only (the OpenAPI body schema carries none); in a project with an `[McpToolHost]`, `APILITE014` refuses one that no `[McpTool]` publishes, and in one without, only a constraint that no validation attribute states, on a property of a REST body. A constraint on such a property is checked by its validation attribute only ([APILITE047](diagnostics.md#apilite047-and-apilite048-one-constraint-stated-twice-on-a-body-member)). |
| `[Authorize]` | method | the action requires an authenticated caller (`IAuthenticator`). |
| `[RequirePermission(permission)]` | method | the action requires a permission: the `Permission` method of the root of the chain of the model its route names, or `IAuthorizer` when there is none. |
| a gate attribute of your own | method | a class of the host's, declared with `[assembly: ApiLiteGate]`: replaces the default question of the model its route, or the tool's `[McpAccess]`, names by the gate's method (an owner check, a member check). Only a declared class is a gate. |
| `[CurrentUser]`, `[CurrentPat]` | parameter | binds the authenticated user id, or the request's credential: on MCP the caller (`McpCaller`) or, for a PAT caller, the host type `IPatMapper<TPat>` returns; `null` on REST. |
| `CancellationToken` (no attribute) | parameter | the request's abort token, handed over by the framework: `RequestAborted` on REST, and on an `[McpTool]` the token of the request that carries the call (cancelled when the client aborts it). It is never an argument a caller sends, never in `inputSchema` or the OpenAPI document, and one is allowed per action. |
| `[McpTool(name)]` | method | the action is also an MCP tool; see the attribute's members for its description, masking and view. |
| `[McpAccess(class)]` | method | how an MCP tool's call is admitted to the models it names: `Bound` (the id is in an argument), `Resolved` (the model's `Resolve` turns an entity id into the model's id) or `Unscoped` (no model applies, with a `Reason`). A host that declares at least one model needs one on every tool; a host that declares none needs none (an `Unscoped` one is accepted and ignored, and a `Bound` or `Resolved` one names a model nobody declares: `APILITE026`). |
| `[McpToolHost]` | class | the partial class the generator completes with the MCP catalogue and the typed dispatcher. |
| `[McpConfiguredMap]` | property | the property is a string-keyed map of fields defined at run time: published as one container in OpenAPI and in the MCP argument schema. See [dynamic fields](dynamic-fields.md). |
| `[AuditPermissionDenial(entityType, attempted)]` | method | on an action with `[RequirePermission]` whose route names a declared model: when the permission check denies, the endpoint calls the method of `[assembly: ApiLiteDenialAudit]` before it answers `403`. `EntityIdRouteParameter` names the `Guid` route parameter that holds the entity id. One declaration per action; `APILITE018` refuses any other. |
| `[McpDenialRows(entityTypes...)]` | method | on the `AuditDenial` member of an `[McpToolHost]` class: the entity types for which that member has an arm that builds a denial row. `APILITE015` refuses a tool whose `AuditDenial` names an entity type the member does not list. |
| `[McpEnvelope]` | class | the type is the structured result of an MCP tool: the generator writes its JSON codec and publishes its schema as the tool's `outputSchema`. |
| `[McpSchemaConst(value)]` | property | the constant the published schema states for the property; `APILITE013` refuses a property whose expression body returns a different constant. |
| `[McpSchemaProse(description)]` | property or class | the description of that node of an envelope's schema: on a property, its node; on a record type, the node of that record; on the envelope type itself, the root node. |
| `[McpSchemaFragment(schema)]` | property | the JSON schema of the property, written once by hand and published verbatim, for a value whose shape the generator cannot derive; refused where a schema can be derived or the property also states a constant. |
| `[WireIgnore]` | property or field | the member is left out of the JSON object the codecs write: always (the default), or under the `Condition` (`WhenWritingDefault`, `WhenWritingNull`). The schema of an envelope does not require a member left out under a condition and does not describe one left out always. |

Request-body DTOs may use the validation attributes of `Neemle.ApiLite.Validation` (`Required`, `Email`, `Url`,
`MaxLength`,
`MinLength`, `Minimum`, `Maximum`, `OneOf`, `Pattern`, `MinItems`, `MaxItems`, `Check`, which names a static method
the build resolves, see [APILITE044](diagnostics.md#apilite044-a-check-the-build-cannot-resolve), and `Valid`, which
checks a nested object with its own rules, see
[APILITE042](diagnostics.md#apilite042-a-validation-attribute-on-a-member-of-a-type-it-does-not-take)) on their
properties.
On a constructor parameter one of them checks nothing and is `APILITE049`: a record that makes a property of the
parameter writes `[property: Required]`. On a parameter of a REST action or of an `[McpTool]` method it is `APILITE006`,
with an ignored `property:` or `field:` target too; a tool of a referenced library is reported at the host, without a
source position. Which bodies those rules are checked on is stated in
[Which body types are validated](#which-body-types-are-validated). What `[Email]` and `[Url]` accept is stated in
[Email and URL formats](#email-and-url-formats).

## Routes, models and gates

**Route-prefix model.** A controller whose `[ApiController]` has a non-empty `prefix`, or `Versioned = true`, is in the
route-prefix model: the route of each action is the global prefix (`[ApiRoutePrefix]`, `/api/v1` by default), the
controller prefix and the action route joined with single slashes. `Versioned = true` is what puts a controller with no
prefix of its own in the model. Any other controller routes each action as written. In the model a leading slash on an
action route is dropped, which `APILITE003` warns about.

**Models.** A model is a kind of resource your application owns: an organisation, a project, a job, a customer, whatever
its domain has. The library knows none of them, and whether an application has any is its own business: a host with no
model declares nothing and no route or tool of it is gated by a model. The application declares a model with `[assembly:
ApiLiteModel(token, idType, typeof(Service), ...)]`. The `token` is the name a route (`{orgId}`) uses for it and the
name an MCP tool gives in `[McpAccess(..., Model = "orgId")]`, whose `Arg` or `IdArg` names the tool argument that
carries the id; the id type is `Guid`, `string`, `int` or `long`, and the service is a class of the host whose methods,
named by the members of the attribute, answer the questions about the model:

| Member | Method of the service | What the generated code asks it |
| --- | --- | --- |
| `Reach` | `Task<bool> M(Guid caller, TId id)` | whether the caller may reach the id: the default question of a route or tool that names the model (a model that declares none is not asked, and its id is still written to the facts when the host declares a facts type) |
| `Parent`, `ParentOf` | `Task<TParentId?> M(TId id)` | `Parent` names the token of the model that holds this one; `ParentOf` finds that parent's id. A parent that is not found refuses the call |
| `Permission` | `Task<bool> M(Guid caller, TRootId id, string permission)` | a `[RequirePermission]`, with the id of the root of the chain; declared on a root model only |
| `Resolve` | `Task<TId?> M(string kind, string idValue)` | turns the id of an entity of a named kind into the id of the model, for a `Resolved` `[McpAccess]` |

Models form chains through `Parent`. A model with no `Parent` is a root; `APILITE057` is a `Parent` that no declaration
declares and `APILITE058` is a cycle. A method that is missing or has another shape is `APILITE056`, a token that is
blank, no identifier or shared by two models is `APILITE055` and a model declared twice is `APILITE054`. The page
[migrating to model declarations](migration-model-declaration.md) shows two complete declarations, quoted from the files
the tests compile.

**Gates.** A gate is an attribute class of the host (an owner check, a member check, a check with a key it takes as a
string argument) written on an action or on a tool method.
`[assembly: ApiLiteGate(typeof(Attribute), Model = "...", Method = nameof(Service.Method))]` declares it; the method has
the shape of `Reach`, with a `string` third parameter when the attribute takes one string constructor argument. A gate
replaces the default `Reach` question of its model for that action or tool. An action or tool carries one gate
(`APILITE021`), a gate is read from a method only, and an attribute that no declaration names is not a gate.
`APILITE065` refuses a gate written with an argument that never reaches the method.

**Routes.** An authenticated action whose route names a declared token runs the model gate of that token: it reads the
id from the route, asks the model's `Reach` (or the gate's method), writes the ids into the host's facts type when one
is declared (`[assembly: ApiLiteFacts]`), and asks `ParentOf` for each parent up the chain, writing each parent's id
too. A route is asked about one model: a route that names two declared tokens is `APILITE002`. The route tokens are
matched ignoring case, as ASP.NET Core matches route values. A token that no model declares is an ordinary route
parameter and is not gated, and a declared token on an action that authenticates nobody is `APILITE040`.

**`SkipResourceGates`.** With `SkipResourceGates = true` the generator runs no model gate for the routes of that
controller, whatever they carry: `APILITE002` is not reported for them, a gate attribute on one of its REST actions is
refused (`APILITE004` or `APILITE020`), as is a permission that needs a model (`APILITE019`). The action must authorize
for itself. The same controller has no default question on MCP.

## What the generators write

Per assembly that references the package directly:

| File | Content |
| --- | --- |
| `ApiLite.Endpoints.g.cs` | `<Assembly>Endpoints.MapApi(app)`: one `Map<Verb>` per action, in the order authenticate, model gate (the id, the question, the facts, the parents), admission stage, permission check, binding, action call, result. |
| `ApiLite.OpenApi.g.cs` | `<Assembly>OpenApi.Paths` and `<Assembly>OpenApi.Schemas`: the OpenAPI paths and component schemas as JSON fragments; `<Assembly>OpenApi.ConfiguredMaps`: the JSON pointer of every `[McpConfiguredMap]` container. |
| `ApiLite.McpTools.g.cs` | the other half of the `[McpToolHost]` class: the tool catalogue, the argument schemas and the typed dispatcher. |
| `ApiLite.JsonCodecs.g.cs` | with the default `ApiLiteJson=jsonlite`: the json.lite reader and writer of every request body, `Outcome<T>` value and `[McpEnvelope]` type, and of every type they reach; see [JSON](json.md). |
| `ApiLite.Validators.g.cs` | `GeneratedValidation.Validate(...)` for each type of the project that has a validation rule and is neither generic nor nested in a generic type; see [Which body types are validated](#which-body-types-are-validated). |
| `ApiLite.SeenMembers.g.cs` | the manifest of the members the generators saw: assembly metadata only, one `Neemle.ApiLite.SeenMembers.v1:<metadata name>` entry per source type of the body graph plus a `#ignore` entry, written by `SeenMembersGenerator` (by the runner under `ApiLitePreCompile=true`) whenever the body graph is not empty. The `APILITE031` analyzer compares it with the final symbols; see [peer generators](peer-generators.md). |
| `ApiLite.Registration.g.cs` | a module initializer that registers the assembly with `ApiLiteRegistry`: its endpoint table, its OpenAPI fragments and every service its controllers need: each constructor parameter of a controller, and per action the admission stage; for an `[Authorize]` action also `IAuthenticator`, the service of each model whose method its hooks call, `IAuthorizer` for a permission check that no root `Permission` method answers, and the service of `[assembly: ApiLiteDenialAudit]` when it audits denials (`MapApiLite()` checks them at start-up). |
| `ApiLite.McpRegistration.g.cs` | when the project has one `[McpToolHost]` class that is not nested or generic, derives from `McpHost` and has a public parameterless constructor, at least one `[McpTool]`, and the default `ApiLiteMcpToolSpec`: the overrides that hand `McpHost` the generated catalogue, output schemas, tool access table, authentication rule and dispatcher (among them `ToolAccess`, with its field `ApiLiteToolAccess`), and a module initializer that registers the host with what each `[McpTool]` needs at start-up, which `MapApiLite()` checks: `IAuthenticator` for an `[Authorize]` tool, the service of each declared model the tool's questions call, `IAuthorizer` for a permission check no root `Permission` method answers, or for a tool that names no model or whose model ids are all `Bound` with an `AbsentReason`, the service of `[assembly: ApiLiteDenialAudit]` for every such host of a project that declares one ([refusals the library decides](#refusals-the-library-decides)), the service of `[assembly: ApiLiteWriteAudit]` for a tool that names `Audit`, and the admission stage when the host binds one of its own. |

The generated code lives in the namespace `Neemle.ApiLite.Generated`. The generators build it as syntax through `Neemle.CSharpComposer`;
no generator renders a text template.

## Which body types are validated

These pairs of a `Neemle.ApiLite.Validation` attribute and a property type make a rule, on a property of the type
or on a readable property of a base type: `[Required]` on a `string`, on a value type whose default the validator treats
as absent (`Guid`, `DateTime`, `DateTimeOffset`, `Int16`, `Int32`, `Int64`, `UInt16`, `UInt32`, `UInt64`, `Byte`,
`SByte`, `Single`, `Double` and `Decimal`; not an enum, `bool`, `Half` or `Int128`), or on a nullable of such a type, or
on a `bool?`, an enum with `?` or a `DateOnly?`, for which only null is absent (`false`, the first member of the enum
and the default date are present); `[Required]` on an `Optional<T>` is a meaningless combination, adds no rule and is
not reported; `[Email]`, `[MinLength]`, `[MaxLength]`, `[OneOf]`, `[Pattern]` and
`[Url]` on a `string` (all of these but `[Required]` also on an `Optional<string>`, see
[Optional and Clearable members](#optional-and-clearable-members)); `[Minimum]` and `[Maximum]` on a
`byte`, `sbyte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `float`, `double` or `decimal`, or the nullable
of one of them; `[MinItems]` and `[MaxItems]` on a `T[]`, `List<T>`, `IReadOnlyList<T>` or `IReadOnlyCollection<T>`
(`[OneOf]`, `[Pattern]`, `[Url]`, `[Minimum]`, `[Maximum]`, `[MinItems]` or `[MaxItems]` on a member of a type it
does not take is `APILITE042`); `[Required]`
on a collection that also carries `[MinItems]` or `[MaxItems]`, for which only
null is absent. `[Check]` and `[Valid]` make a rule by the conditions of their own sections
([APILITE044](diagnostics.md#apilite044-a-check-the-build-cannot-resolve) and
[APILITE042](diagnostics.md#apilite042-a-validation-attribute-on-a-member-of-a-type-it-does-not-take)),
and not by a pair of this list. Rules are checked
on a **REST** body and on the body shape of an **MCP** tool, and only where the project generates a validator for the
exact type of the body parameter:

- A validator is generated for a type declared in the project's source that has at least one rule (a type with no
  rule has none), is neither generic nor nested in a generic type, and can be named by the generated code: it and
  every type around it is public, internal or protected internal, and is not obsolete as an error
  (`[Obsolete(message, true)]`). A derived type is
  checked against its own rules and those of its base types. The endpoint calls the validator before the action and
  answers `400` with `{"error": "<message>"}` when it refuses; a body declared `Payload?` (a nullable struct) is checked
  as `Payload`.
- A body type declared in a referenced assembly, a generic type, a type the generated code cannot name and a type nested
  in a generic type get no validator, so the endpoint accepts them unchecked; when such a type has rules, `APILITE030` reports it at the body parameter, once
  for each route of the action. A type with no rule is not reported.
- A property of the type itself that carries a rule but that the generated validator cannot read (a static property, an
  indexer, a property that is obsolete as an error, a property with no getter or with a private or protected getter) is
  given no rule, because the code the rule
  would need does not compile; `APILITE032` reports it at the property, and its value is accepted unchecked. The
  warning is located by file and span, so `NoWarn` reaches it and `#pragma warning disable` does not. A type that
  could get a validator and whose only rule is on such a property is reported with `APILITE032` alone, as on REST, and
  gets no `APILITE030`. Such a property inherited from a base class declared in a referenced assembly is reported with
  `APILITE032` at the inheriting type of this project, naming the base member; where a type of this project overrides
  it, it is reported at the override, for every rule of the base, one the validator could not use included. An override
  that declares only a setter is read through the getter it inherits. An internal getter of another assembly is not
  read, with or without `InternalsVisibleTo`. A rule on a member typed by a type parameter is judged at the type that
  closes the parameter, and `APILITE032` is reported there. A member the compiler does not import from a referenced
  assembly (a private one, or a non-virtual internal one it is not granted) is not seen and not reported.
- A member of the same name that the validator can see (a public one, or an internal one of this project or of an
  assembly that grants it `InternalsVisibleTo`) hides a base property: the validator reads the hiding member by that
  name, so the base property's rules are not checked. `APILITE032` reports this at the inheriting type, naming the base
  member, when the base property is public and a request could fill it (a public setter or `init`, `[JsonInclude]`, or a
  constructor parameter of its name), unless a public instance property of that name takes its place in the request
  body. A property takes that place when it is not always ignored (`[JsonIgnore]`; on the `jsonlite` path also
  `[JsonLiteIgnore]`, `[WireIgnore]` and the `JsonLiteIgnoreAttributes` names) and has the same JSON name
  (`[JsonPropertyName]`; on the `jsonlite` path also `[JsonLiteName]`). On the `jsonlite` path a property with neither
  is compared by its camelCase name. On the `stj` path the generator does not read the context's naming policy, so both
  properties must have no `[JsonPropertyName]` or the same one. No check is added for the base rule: the `jsonlite`
  codec does not fill a hidden property, so a `[Required]` check would refuse every request. With `ApiLiteJson=stj` the
  request value can reach the hidden property, and it is then accepted unchecked. A rule that already draws
  `APILITE041`, `APILITE042` or `APILITE043` gets no second report. The warning can be drawn for a property nothing
  fills: a base property that is itself `[JsonIgnore]`, a constructor parameter the serializer does not use, or under
  `stj` a name attribute that spells the name the context's policy would write anyway. Only public constructors count,
  so a value that only a non-public `[JsonConstructor]` binds to a hidden property is not reported.
- A rule written on a property of an interface is not read by the validator of a type that implements the interface.
  `APILITE032` reports it at the implementing type, naming the interface member, unless the property the validator reads
  there states the same attribute with the same arguments (the `Exclusive` flag included); a property that hides the
  implementing one with `new` is the property the validator reads, so it is the one that has to state the rule. A default implementation in an
  interface is never read. It is reported once, at the first type of this project that leaves it unread, and not again
  by the types that inherit it; a rule that a generic base could not judge while open (`[Required]` on a `T` of the
  interface) is judged and reported at the type that closes the base. A type whose base leaves an interface rule unread
  counts as having rules for `APILITE030`. An interface that is itself the declared body type is validated by its own
  properties.
- A body declared as an array is not validated, and neither the array nor its element type is reported: the rules of the
  element type are not applied to the elements.
- An MCP tool that takes a body shape (a positional record or class bound member by member from the tool's arguments) is
  checked by the same validator, with the same predicate that says whether one exists for the type: the generated
  wrapper calls it after the tool's admission and before the action, and a refusal is the tool error carrying the
  validator's text (`Name is required`, the text REST puts in `{"error": "..."}`). The call is written only when every
  property a rule is on is a positional member the wrapper binds: a rule on any other property would read a value the
  tool never sets. A shape whose rules cannot be checked is not checked and is reported at the parameter: with
  `APILITE030` when no validator is generated for its type, as for a REST endpoint, and with `APILITE033` when a rule
  is on a member the tool does not bind. An MCP tool's scalar arguments are checked against its declared
  argument contract by [`McpToolIndex`](#serving-mcp-from-your-own-endpoint).

`[Minimum(bound)]` and `[Maximum(bound)]` check a number against a bound, inclusive unless `Exclusive = true`, in the type
of the member (a `long` or a `ulong` is compared as that integer, never through a `double`; a `decimal` against a
decimal; a `float` against the bound rounded to `float`, a `double` as a `double`), and refuse a value past it with `{Name} must be at least {Min}` or
`{Name} must be at most {Max}` (the `[ApiParam]` wording, and the same digits in `{Min}` and `{Max}`). With
`Exclusive = true` the bound itself is refused too, and the text is `{Name} must be greater than {Min}` or
`{Name} must be less than {Max}`. `ErrorMessage` and `Code` work as on the other attributes (`ErrorMessage` replaces
either text), and `{Min}` is the placeholder of `[Minimum]`, `{Max}` of `[Maximum]`. A null `int?` passes (`[Required]`
refuses it); on an `Optional<T>` or a `Clearable<T>` the rule runs only when the member holds a value. A `float` or
`double` that is NaN or an infinity is refused by each of the two with that rule's message. The bound is written with the
`(long)` or the `(double)` constructor: a `ulong` bound above `long.MaxValue` cannot be written either way without losing
digits: a [stated limit](#stated-limits-of-validation), not worked around. A `(double)` bound on a `decimal` or an integer member is
compared exactly: a whole-number one as the integer the `double` holds, every digit of it (where the shortest
round-trip text would name a neighbour, the refusal and the schema write that integer), one with a fraction through
its shortest round-trip text. A `(double)` bound that is NaN or an infinity, or that decimal
cannot hold (outside its range, or with more digits than it keeps) on a member compared in decimal, is `APILITE042`, as a
member of a type the attribute does not take is; so is a whole-number bound outside the range of an integer member
(`[Maximum(300)]` on a `byte`, `[Minimum(-1)]` on a `uint`), and a `[Minimum]` above the `[Maximum]` of the same member
(or equal to it with either `Exclusive`). A bound with a fraction on an integer member is not reported: it compares
exactly, between two integers.

`[OneOf("a", "b")]` and `[OneOf(typeof(Vocabulary))]` check a `string` against a closed set, compared as
`ApiParamChecks.InSet` compares it (the value as sent, ordinal: nothing is trimmed and no case is folded), and refuse
any other with `{Name} must be one of: {Values}`, the values joined with `, `. A null passes (`[Required]` refuses it); the empty
string is checked like any other. The vocabulary is read as `[ApiParam(ValuesFrom = ...)]` reads it: an enum, whose
member names are the set. A set with no value, or a vocabulary `ValuesFrom` would refuse, is `APILITE042`, and so is
`[OneOf]` on a member of any other type than `string` (an `Optional<string>` is taken).

`[Pattern(regex)]` checks a `string` against a .NET regular expression and refuses one that does not match with
`{Name} is not in the expected format`; `{Pattern}` is a placeholder of `ErrorMessage`. The match is `Regex.IsMatch` as
.NET defines it: no anchors are added, so write `\A` and `\z` to match the whole value (`$` also matches before a final
line feed), and `.` and a character class count UTF-16 code units, so a character outside the Basic Multilingual Plane
is two. Every string the member holds is tested, the empty string included; a null is not (`[Required]` refuses it), and
on an `Optional<string>` the rule runs only when the member holds a value. The expression is built once for each distinct pattern, with the NonBacktracking
engine and `CultureInvariant`, so the request's culture does not change what matches and the time of a match grows
linearly with the length of the value. `[Pattern]` checks a value of at most 1000 characters (UTF-16 code units). A
longer value is refused with the rule's message, as a value that does not match is, and the expression is not run on it,
so do not put `[Pattern]` on a member whose values may be longer; `[MinLength]` and `[MaxLength]` check a value of any
length. A match that runs longer than 250 milliseconds counts as a failed match and is answered with the rule's message.
The limit is checked at intervals, so a match can run past it, and on a loaded host a value can be refused although it
matches: not every matching value is promised to pass. A pattern the engine cannot build is `APILITE043`, and
`[Pattern]` on a member of any other type than `string` is `APILITE042`.

`[MinItems(n)]` and `[MaxItems(n)]` check how many elements a `T[]`, a `List<T>`, an `IReadOnlyList<T>` or an
`IReadOnlyCollection<T>` holds (an `Optional<T>` of one is taken, and checked only when it holds a value) and refuse
with `{Name} must have at least {Min} items` or `{Name} must have at most {Max} items`. The check reads `Length` or
`Count` and walks nothing. A null passes; `[Required]` on the same member refuses it with its own text, and on a
collection with neither of the two `[Required]` adds no rule, as before. Any other type is `APILITE042`, a `string`, a
dictionary and an `IEnumerable<T>` included; so is a negative bound, and a `[MinItems]` above the `[MaxItems]` of the
same member (equal bounds state one size). The check runs on the body after it has been read, so it does not limit how
much of a request is read. An MCP body shape binds a `List<T>` or an `IReadOnlyList<T>` and no other of the four, and
the size checked is that of the list the binder built: an empty set of strings is refused by the binder before the
validator, a single string given for the set is one element, and an entry of a set of `Guid` that is not a UUID string
is refused by the binder before the validator, so no entry is dropped and every entry is counted.

Four warnings are about a body that is not checked completely. `APILITE030` is a validation rule the generators saw but
could not emit a validator for. `APILITE033` is a rule on a member an MCP tool never sets. `APILITE031` is a public
property of a type the ApiLite generators read that they never saw, because another generator added it after they read
the type, so the generated JSON codec, OpenAPI and MCP schemas and validators leave it out; the analyzer finds it by
comparing the final symbols of the type with the generated manifest (`ApiLite.SeenMembers.g.cs`). `APILITE030` and
`APILITE031` are disjoint. `APILITE032` is a rule on a property that the validator cannot read, of the type itself or
inherited from a referenced base class; it can come with either. A body can have any of them, or none. How a member
added by another generator is made visible, and where the warning stops, are on the page
[Generators that work with the ApiLite generators](peer-generators.md); the ids are in
[diagnostics](diagnostics.md).

### Values are checked as sent

No check trims, folds or completes a value before it judges it, on REST or on MCP, and the action receives the value
as sent. The elements of a set of strings, and a single string given for the set, reach the validator, a `[Check]`
method and the action unchanged; a blank element, a blank single string and an empty array are refused.

A route value, a query value or an MCP argument that is read as a number, a boolean, a date or a UUID, and carries white
space or a NUL character at either end (`?count=%205`), is refused: `400` on REST, a tool error on MCP. A request body
takes no padding there either, with one known limit: an enum written as a number in a string (`" 1"`) is trimmed by the
JSON codec (`Neemle.JsonLite`) before it is read.

`[ApiParam]` constraints on a route or query parameter are checked by the endpoint and, when the same method is also an
`[McpTool]`, by the tool, with the endpoint's text in a `Validation` tool error. A tool that asks a model or a
permission checks them before its model, admission and permission questions; a tool that asks neither checks an argument
of the route before admission and a query argument after it. `Single` there means at most one element of the array, a
set is checked element by element, and an argument that was not sent is not checked. A bound equal to the value is met:
a `float` query parameter is compared with the bound rounded to `float`, a `long` or a `decimal` one in `decimal` when
`decimal` holds the bound. The bound is the `double` the attribute holds, read as on a `[Maximum]` body member: a whole
number is the integer the `double` holds (2^58 is compared, and written in the refusal and the OpenAPI document, as
`288230376151711744`), a fraction is its shortest round-trip text. A number that a `double` cannot hold, such as
`9007199254740993`, is rounded by the compiler before it is read. `ValuesFrom` is checked on neither surface.
`tools/list` carries no keyword for these `[ApiParam]` constraints.

A date or date-time that is read from a route, a query, an MCP argument or a `Format` constraint writes its year, month
and day; a text that leaves one out (`5/6`, `10:30`) is refused, not completed from the server's clock. A `uuid`,
`date` or `date-time` format refuses surrounding white space. A number that a request body reads into an enum is one
that a member names, or on a `[Flags]` enum a combination of them (zero only when a member is zero); any other is
`400 {"error":"invalid JSON body"}`. A converter of the application's own reads its values as it reads them.

### Rules in the OpenAPI document

The property schema of a request body states the rules the validator checks on it: `enum`, `pattern` (the .NET text,
which an ECMA-262 reader may read differently; with `maxLength` 1000, the longest value a `[Pattern]` takes),
`minimum`, `maximum`, `minItems`, `maxItems` and `format: "uri"`. `format: "email"`, `minLength` and the `maxLength` of
`[MaxLength]` are published when `ApiLitePublishValidation` is `true`. `[Check]` publishes nothing.

A component schema states its rules only where every request body that reaches it is checked: it is the body of a type
that has a validator, or a `[Valid]` member of a checked type. A component that is also reached another way (a member
without `[Valid]`, a dictionary value, a collection or dictionary as the body, a type with no validator, anything below
those, in any controller) states none. `required` is published as
before. With an OpenAPI version of `3.1.x`, `OpenApiDocument.Compose` writes an exclusive bound in the 3.1 form.

`tools/list` states the same keywords on the arguments of a body shape, exactly when the tool calls the shape's
validator, with an exclusive bound in the JSON Schema form. `[Required]` adds nothing to `required`. The rules of nested
objects and elements are enforced and not published, since the argument schema has no nested node. A catalogue written by
hand publishes what it writes.

### Email and URL formats

`[Email]` and `[Url]` check a `string` and refuse with `{Name} must be a valid email` (code `email`) or
`{Name} must be a valid URL` (code `url`); `ErrorMessage` and `Code` work as on the other attributes. A null and an
empty string pass (`[Required]` refuses them), a string of whitespace is refused, and an `Optional<string>` is checked
when it holds a value. The value is checked as the client sent it: nothing is trimmed, normalised, case-folded or
converted to punycode, and the action receives the string unchanged. The same two checks are
`Neemle.ApiLite.ValidationFormats.IsEmail` and `IsUrl` for a host's own code (both answer `false` for null and `""`).

A domain name, in both, is labels joined by `.`: each label 1 to 63 characters (code points) of Unicode letters, marks
and decimal digits, `-`, U+200C, U+200D and U+00B7, not starting or ending with `-` and not starting with a mark.
`xn--` labels pass as ASCII. It is a syntax check: not full IDNA2008, no look-alike check and no DNS lookup.

**Email.** Exactly one `@`. The address is at most 254 octets of UTF-8 and the part before `@` 1 to 64 octets. That
part is a dot-atom: ASCII letters, digits and ``!#$%&'*+-/=?^_`{|}~``, single dots between them, U+200C, U+200D and any
non-ASCII character that is no control, format, separator, private-use or unassigned character. The domain has two or
more labels and its last label is not all digits. Refused: a quoted local part, an IP address as the domain, a display
name, whitespace anywhere, a trailing dot and an unpaired surrogate.

**URL.** At most 2048 characters (UTF-16 code units). `http://` or `https://`, in any case. The host is a domain name
(one label is enough, at most 253 characters (UTF-16 code units), no trailing dot), a dotted-quad IPv4 address (each
part 0 to 255 with no leading zero; required when the last label is all digits) or an IPv6 address in brackets; an
optional port 1 to 65535; no user name and no password. Refused anywhere: whitespace, control characters, format
characters other than U+200C and U+200D, an unpaired surrogate, `\`, `<`, `>` and `"`.

`[Url]` checks the form only. It is **not a guard against server-side request forgery**: `http://127.0.0.1` passes, so a
host that fetches the address decides which hosts it may reach. `[Url]` on a member of another type is `APILITE042`;
`[Email]` on another type is ignored, as before.

**Behaviour change.** `[Email]` used to refuse only a string without `@`. A value that passed for that reason alone is
now refused, on REST and MCP, also a stored value that a client sends back: `user@localhost`, `john..doe@x.com`, a
trailing space, a quoted local part. `[Pattern("@")]` keeps the old leniency.

**Phone numbers.** The library has no phone rule. A host checks a phone number with a `[Check]` method of its own;
[demo-phone](../demo-phone/PhoneRules.cs) shows one over Google's libphonenumber.

### Attribute reference

Every attribute of `Neemle.ApiLite.Validation`, the member types it checks, its default text, the code it answers with
in [list mode](#first-error-or-every-error), the keyword a schema states for it and how far that keyword says what the
validator checks (`exact`, `approximate` or `none`). `T?` below is `Nullable<T>`.

| Attribute | Member types | Default text | Code | Schema keyword | Fidelity |
| --- | --- | --- | --- | --- | --- |
| `[Required]` | `string`; `Guid`, `DateTime`, `DateTimeOffset`, the integer types up to 64 bits, `float`, `double`, `decimal` and their `T?`; `bool?`, an enum with `?`, `DateOnly?`; a collection that has `[MinItems]` or `[MaxItems]` | `{Name} is required` | `required` | `required`, in the OpenAPI body schema only | approximate |
| `[Email]` | `string` | `{Name} must be a valid email` | `email` | `format: "email"`, with `ApiLitePublishValidation` | approximate |
| `[MinLength]` | `string` | `{Name} must be at least {Min} characters` | `minLength` | `minLength`, with `ApiLitePublishValidation` | approximate |
| `[MaxLength]` | `string` | `{Name} must be at most {Max} characters` | `maxLength` | `maxLength`, with `ApiLitePublishValidation` | approximate |
| `[Minimum]` | the integer types up to 64 bits, `float`, `double`, `decimal` and their `T?` | `{Name} must be at least {Min}`, or `greater than` with `Exclusive` | `minimum` | `minimum`, or `exclusiveMinimum` | approximate |
| `[Maximum]` | as `[Minimum]` | `{Name} must be at most {Max}`, or `less than` with `Exclusive` | `maximum` | `maximum`, or `exclusiveMaximum` | approximate |
| `[OneOf]` | `string` | `{Name} must be one of: {Values}` | `oneOf` | `enum` | exact |
| `[Pattern]` | `string` | `{Name} is not in the expected format` | `pattern` | `pattern`, and `maxLength: 1000` | approximate |
| `[Url]` | `string` | `{Name} must be a valid URL` | `url` | `format: "uri"` | approximate |
| `[MinItems]` | `T[]`, `List<T>`, `IReadOnlyList<T>`, `IReadOnlyCollection<T>` | `{Name} must have at least {Min} items` | `minItems` | `minItems` | exact |
| `[MaxItems]` | as `[MinItems]` | `{Name} must have at most {Max} items` | `maxItems` | `maxItems` | exact |
| `[Check]` | any type | `{Name} is not valid` | `check` | none | none |
| `[Valid]` | a class of this project that has a rule, or one of the four collections of it | the nested rule's | the nested rule's | none of its own | none |

`[Required]`, `[Email]`, `[MinLength]` and `[MaxLength]` on a member of another type make no rule and are not
reported. The others report it: `APILITE042`, or `APILITE044` for a `[Check]` whose method does not take the member.

### Messages and codes

Every attribute but `[Valid]` takes a `Code`, which replaces the default code, and an `ErrorMessage`, which replaces the
default text. On a `[Check]` whose method is `static string?` the method owns the text, so `ErrorMessage` there is the
build error [APILITE044](diagnostics.md#apilite044-a-check-the-build-cannot-resolve). The answer of the default
first-error mode carries the text alone; the code is in the `errors` array of the list mode. An `ErrorMessage` is a
template that is read when the project builds:

| Placeholder | Value | Attributes |
| --- | --- | --- |
| `{Name}` | the property's name | all |
| `{Field}` | the path of the member from the body (`items[2].name`): JSON names on REST, camel-cased member names on MCP | all |
| `{Min}` | the lower bound | `[MinLength]`, `[Minimum]`, `[MinItems]` |
| `{Max}` | the upper bound | `[MaxLength]`, `[Maximum]`, `[MaxItems]` |
| `{Values}` | the set, joined with `, ` | `[OneOf]` |
| `{Pattern}` | the regular expression | `[Pattern]` |

`{{` and `}}` are a literal brace. A placeholder the attribute does not take, a brace with no partner, `{}`, a format
specifier such as `{Min:N0}`, a blank text and a `Code` that does not start with a letter or holds anything but letters,
digits, `_`, `.` and `-` are [APILITE041](diagnostics.md#apilite041-an-errormessage-or-a-code-a-validation-attribute-cannot-use).
No placeholder holds a value of the request.

```csharp
public sealed record Payload(
    [property: Required(ErrorMessage = "Give {Name} as {Field}", Code = "need")] string? Name,
    [property: Email(ErrorMessage = "{Field} is no address", Code = "mail")] string? Mail,
    [property: MinLength(5, ErrorMessage = "{Field} needs {Min} or more", Code = "short")] string? Code,
    [property: MaxLength(3, ErrorMessage = "{Field} holds {Max} at most", Code = "long")] string? Tag);
```

A `code` of `abc` is refused with `code needs 5 or more`, a `tag` of `abcd` with `tag holds 3 at most`.

### Optional and Clearable members

Every rule but `[Required]` also checks the value inside an `Optional<T>` or a `Clearable<T>`, when the rule takes `T`:
on an `Optional<T>` when the member was sent and is not null, on a `Clearable<T>` when a value is set. `[Required]` on
either adds no rule, since a member that may be absent is what the wrapper is for.

```csharp
public sealed record Profile(
    [property: Email(ErrorMessage = "{Field} is no address")] Optional<string> ContactMail = default,
    [property: MinLength(3)] Optional<string> Code = default,
    [property: MaxLength(3)] Optional<string> Tag = default,
    [property: Email, MinLength(3), MaxLength(9)] Clearable<int> Level = default);
```

The three attributes of `Level` make no rule: none of them takes an `int`.

### Nested objects and collections

A nested object is checked only where its member carries `[Valid]`; its rules run in the position of that member. In a
collection each element is checked in index order, a null collection is skipped, a null element is skipped when its type
is annotated as nullable and refused (`<path> must not be null`) when it is not. `[MinItems]` and `[MaxItems]` run
before the elements. A cycle of `[Valid]` members is the build error
[APILITE045](diagnostics.md#apilite045-a-valid-member-on-a-cycle-of-nested-objects). An MCP tool binds a list of objects
and checks each element; it does not bind a single nested object.

```csharp
public sealed record Item(
    [property: Required(ErrorMessage = "{Field} is needed")] string? Name = null,
    [property: MaxLength(3, ErrorMessage = "{Field} is too long")] string? Tag = null);

public sealed record Order(
    [property: Required] string? Customer = null,
    [property: Valid] IReadOnlyList<Item>? Items = null,
    [property: Valid] Optional<List<Item>> Extras = default,
    [property: Valid] Item[]? Spares = null,
    [property: Valid, JsonPropertyName("the_items")] List<Item>? TheItems = null);
```

`{"customer":"c","items":[{"name":"a"},{"name":"b"},{}]}` is answered `items[2].name is needed`, and
`{"customer":"c","the_items":[{"name":"a"},null]}` is answered `the_items[1] must not be null`.

### Check methods

`[Check(nameof(Method))]` calls a static method of the type that declares the member, `[Check(typeof(Holder),
nameof(Method))]` one of another type. The method is `static bool M(T)`, where `false` refuses with the rule's message,
or `static string? M(T)`, where a text refuses with that text and `null` passes. `T` may be any type that takes the
member's value: the member's type, a base class or an interface of it, `object`, or the `Nullable` of a value type the
member is. The generated validator calls the method directly, once, with the member's value, a null included; inside an
`Optional<T>` or a `Clearable<T>` it is called as the other rules are. Where `[Required]` takes the member's type, put
it before the check; elsewhere the method handles null itself. What the build cannot resolve is
[APILITE044](diagnostics.md#apilite044-a-check-the-build-cannot-resolve).

```csharp
public sealed record Payload(
    [property: Check(typeof(Rules), nameof(Rules.Sane))] string? Name,
    [property: Check(typeof(Rules), nameof(Rules.Say))] string? Note,
    [property: Check(typeof(Rules), nameof(Rules.Explode))] string? Boom);
```

The text a `string?` method returns is answered as it is: it is application text, so the method must not put into it what
a caller may not read.

An exception of the method is not caught. It is turned into neither a pass nor a refusal, over REST and over `tools/call`,
and ends in the host's own handling of an unhandled exception. A Production host with no handler of its own answers `500`
with an empty body. In Development a host's developer exception page answers with the exception's text; that is the
host's behaviour and no contract of this library.

### Members left out or sent as null

In the default first-error mode a REST body that leaves out a required member is answered
`400 {"error":"<path> is required"}`, and one that sends JSON `null` for a member, a list element or a dictionary value
that takes no `null` is answered `400 {"error":"<path> must not be null"}`; the action does not run. No validation
attribute or validator is needed. The path is in JSON names with indexes (`lines[1].sku`, `prices.x` for a dictionary
value; a key longer than 80 characters is cut). A member is required when it is marked (`required`, `[JsonRequired]`, or
`[JsonLiteRequired]` on the `jsonlite` path), or when it is non-nullable, a value type included, and has no value of its
own to keep, such as a constructor parameter default or an initializer. A non-nullable member takes no `null` even when
it may be left out. `Optional<T>`, `Clearable<T>`, `StrictNumeric<T>` and any-JSON members are required only when
marked, and take `null`, except an `Optional<T>` of a non-nullable value type. A member with its own `[JsonConverter]`
(the string-enum converter aside) is required only when marked, and its `null` is not judged here. The limits for
constructors, `init` members, referenced assemblies and `stj` converters are under **Unreadable values** in the
[configuration manual](configuration-manual.md). One such member is named, one nearer the top of the body before one
nested deeper. A `[McpConfiguredMap]` check or a validation rule that refuses answers first, with its own text:
`[MinLength(2)]` on a left-out `string Code` answers `Code must be at least 2 characters`, not `code is required`. A
body the JSON reader refuses is answered with the member's text where one is found, and `invalid JSON body` where none
is. `ApiLiteValidationErrors=list` is the next section's subject; what an MCP tool call answers is under **MCP, required
body members** in the manual.

### First error or every error

By default (`ApiLiteValidationErrors=first`) a body refusal is the first failed rule: members in declaration order, the
attributes of a member in their order, nested objects in the place of their member. With `list` every failed rule is
collected, up to 100; `error` stays the first one, and `"truncated": true` says that more failed. Within one member a
`[Check]` and a `[Valid]` run only when no earlier rule of that member failed. `field` is the name a request uses: the
JSON name on REST, and on MCP the argument name the client sent, also where the tool reads the member under another name
(`Arguments`). For this body type

```csharp
public sealed class Line
{
    [Required, JsonPropertyName("item_sku")] public string? Sku { get; set; }
}

public sealed class Body
{
    [Required, JsonPropertyName("user_name")] public string? Name { get; set; }

    [MinLength(2, ErrorMessage = "say \"{Field}\" \\ twice")] public string? Tag { get; set; }

    [Required, Pattern("^x+$"), Check(typeof(Rules), nameof(Rules.Explodes))]
    public string? Code { get; set; }

    [Valid] public List<Line>? Lines { get; set; }
}
```

the request `{"tag":"a","code":"y","lines":[{"item_sku":"s"},{}]}` is answered `400` with (line breaks added)

```json
{"error":"Name is required","errors":[
{"field":"user_name","code":"required","message":"Name is required"},
{"field":"tag","code":"minLength","message":"say \"tag\" \\ twice"},
{"field":"code","code":"pattern","message":"Code is not in the expected format"},
{"field":"lines[1].item_sku","code":"required","message":"Sku is required"}]}
```

and in the default mode `{"error":"Name is required"}`. An MCP tool error keeps the first text and carries `errors` in
its envelope.

After the entries of the rules, with the code `required`, the array lists required members the call did not send
(required by the type or a `required` mark, not by `[Required]`; see the
[configuration manual](configuration-manual.md)). On REST these are every such member left out, at any depth, and every
member, list element or dictionary value sent as `null` where its type has none. On MCP these are a non-nullable list
member of the body that is left out or `null`, and a top-level member marked `required` that may be `null` and is left
out (an explicit `null` is taken; for a number, a boolean, a UUID or a date a blank string counts as left out). On MCP, a
required member missing inside a list element, a marked one included, is not an entry: the call gets the single error and
no `errors` (a `[Required]` rule in a `[Valid]` element is a rule and keeps its entry). A field a rule has reported keeps
the rule's entry. A body with no validator lists its missing members too, and so, on REST, does a JSON body the reader
refuses. Every other refusal made before the validator runs (a body that is not JSON, a route, query or `[ApiParam]`
constraint, an argument that cannot be read) is the same in both modes and carries no `errors`.

The two properties, `ApiLiteValidationErrors` and `ApiLitePublishValidation`, are in
[build properties](build-properties.md#validation).

### Rules and ApiParam

`[ApiParam]` states constraints on a route or query parameter. The endpoint checks them, and so does the MCP tool of the
same method. It is a shorter way to say what the validation rules say, and a library check of the input only, so what a
caller may do with a value stays with the application. On a body member use the validation attributes. A member that states one constraint both ways is checked and
published by the validation attribute: two different values are an error, the same value a warning
([APILITE047 and APILITE048](diagnostics.md#apilite047-and-apilite048-one-constraint-stated-twice-on-a-body-member)).

### Stated limits of validation

- On MCP, `{Field}` in a message is the camel-cased member name, also where the tool reads the member under another
  argument name; `errors[].field` gives the argument name. The REST answer and the OpenAPI key use the codec's name,
  which differs from the camel-cased member name for an acronym (`URL` is `url` and `uRL`) and under
  `[JsonPropertyName]`.
- A `ulong` bound above `long.MaxValue` cannot be written.
- `[Pattern]` adds no anchors, and `$` also matches before a final line feed. `[Pattern]`, `[MinLength]` and
  `[MaxLength]` count UTF-16 code units, while a schema's `minLength` and `maxLength` count code points, so a published
  length is not exact for text outside the Basic Multilingual Plane.
- `[MinLength]` refuses `null` on a `string` or `string?` member, so also a member left out with no default; the rule
  alone does not put the member in the OpenAPI `required` list, so a `string?` member stays out of it.
- The text of a `string?` check is trusted application text and is answered unchanged.
- A validation attribute that another source generator adds to an existing member is not seen.
- With `ApiLiteJson=stj` the runtime ships no converter that reads an `Optional<T>` or a `Clearable<T>`: without one in
  the application's context a plain value for such a member is `400 {"error":"invalid JSON body"}`. The validator is the
  same text on both paths. The list form under `stj` is tested on REST only.
- An MCP tool does not bind an `Optional<T>` member of a body shape (the build refuses the tool). A `Clearable` of a
  type bound by `ApiLiteClearable` is not recognised by the validator and gets no rule.
- The list form has in-process endpoint tests only; it has not been checked with `curl` against a running service.

## The host contract

The generated code calls a few members by name. Some of them it finds on types the host names in assembly declarations
(see [Routes, models and gates](#routes-models-and-gates)), and the rest on types the build properties name (see [build
properties](build-properties.md)), so a host can keep its own types and point the generated code at them.

| Binding | Members the generated code calls |
| --- | --- |
| `ApiLiteApiHelpers` | `Unauthorized()`, `Forbidden()`, `ToResult<T>(Outcome<T>, Func<T?, IResult>)` |
| `ApiLiteAdmissionStage` | `AdmitAsync(HttpContext)` |
| `[assembly: ApiLiteModel]` service | the `Reach`, `ParentOf`, `Permission` and `Resolve` methods the declaration names, and the methods of the gates declared on the model |
| `[assembly: ApiLiteFacts]` type | static `Of(HttpContext)`, and a settable member for each model, named after its token with the first letter in upper case and typed as the id type made nullable |
| `[assembly: ApiLiteDenialAudit]` service | the declared method, with the parameters it names: `actor`, `entityType`, `entityId`, `attempted` and model tokens |
| `[assembly: ApiLiteWriteAudit]` service | the declared method, with the parameters it names: `actor`, `entityType`, `entityId`, `action` and model tokens |
| `[McpToolHost]` class | `AuditDenial(...)` when a tool names `AuditDenial` (with `[McpDenialRows]`) |
| `IAuthorizer` | `HasPermissionAsync(userId, permission)` |

The two bindings named by build properties (`ApiLiteApiHelpers` and `ApiLiteAdmissionStage`) default to a type the
runtime ships; the other rows name types of the host, which have no default. Authentication and authorization are
registered by the host in dependency injection: `IAuthenticator`, `IAuthorizer` and the service class of every
declaration that a route or a tool calls. The library supplies no implementation of these. `AddApiLite()` registers an
internal `IAuthenticator` only when the host registered none, and it answers only from the providers configured with
`options.Auth`; at start-up it counts as none. An action or tool that needs authentication is refused unless the host
registered an `IAuthenticator` or a provider is configured for that surface (`options.Auth.Rest` or `options.Auth.Mcp`),
and a registered `IAuthenticator` serves a surface only while no surface is configured, or after
`UseRegisteredAuthenticator()` on it.

## Serving: AddApiLite and MapApiLite

`AddApiLite(options)` registers `ApiLiteOptions` (OpenAPI title and version, the OpenAPI and MCP paths, the MCP server
name and instructions), `OpenAdmissionStage` as the default `IAdmissionStage` and the HTTP context accessor (an MCP tool
call reaches the admission stage with its request through it). `MapApiLite()` then:

1. refuses to start when no generated module is registered, when more than one MCP host is, or when a service an action
   resolves is not registered (the message names each service and the actions that need it);
2. maps every registered endpoint table;
3. serves `GET /openapi.json`, assembled from every module's fragments;
4. serves `POST /mcp` when an MCP host is registered: JSON-RPC `initialize`, `ping`, `tools/list` and `tools/call`, with
   the argument checks of `McpToolIndex` before dispatch (see [below](#serving-mcp-from-your-own-endpoint)). In a host
   that configures no surface with `options.Auth`, the registered `IAuthenticator` is asked for every MCP call (`401`
   without a caller), and a host that registered none is served an anonymous caller; once a surface is configured, its
   providers decide (`401` for a challenge, a failure or no outcome). Then a body that is not declared JSON
   (`application/json`, a charset parameter or a `+json` suffix) is refused `415` before it is read. What a tool
   requires of its caller is in [Security and admission](#security-and-admission-rest-and-mcp).

## Security and admission: REST and MCP

The providers that name a caller, their order, the PAT provider and ASP.NET delegation are in
[authentication](authentication.md). The attributes and options this adds:

| Name | What it does |
| --- | --- |
| `[Authorize(Scheme = "a,b")]` | only the named providers may authenticate the caller of the action or tool |
| `[CurrentPat]` on a host type | on MCP, filled by `IPatMapper<TPat>` for a PAT caller |
| `options.Auth.Rest`, `options.Auth.Mcp` | the ordered provider list of each surface |
| `options.Auth.ProviderTimeout` | the time one provider has; default 5 seconds |

The subjects of all providers share one namespace of user ids: the subject a provider answers is the user id on both
surfaces, with no provider name added, so keeping the subjects of different providers apart is the application's job
([authentication](authentication.md#providers)).

An action requires authentication when its class or method carries `[Authorize]`, when it carries `[RequirePermission]`,
or when a parameter carries `[CurrentUser]`; its permission is the `[RequirePermission]` argument. The generators read
this in one place (`ActionSecurity`), so an action that is both a REST endpoint and an `[McpTool]` is private on both or
public on both. There is no `[AllowAnonymous]` and no policy name.

In this order, on both surfaces:

1. Authentication. REST: `IAuthenticator`; no caller answers `401 {"error":"Unauthorized"}`. MCP: a caller whose
   `McpCaller.UserId` is missing or is the empty Guid is refused on a private tool with the tool error of kind
   `Forbidden` and the text `Unauthorized`. A caller whose subject is not a Guid is a bad request where the current
   user is needed as a Guid, with the text `the current user's identifier is not a GUID`: MCP answers every private
   tool with the tool error of kind `Validation`; REST answers `400 {"error":...}` on an endpoint with a `Guid`
   `[CurrentUser]`, a model gate, a route ownership hook or a denial audit that takes the actor, and on every
   authenticated endpoint where `ApiLiteActorEnter` is bound. Any other REST endpoint serves that caller, and
   `IAuthorizer` is asked about the subject text as sent. A public MCP tool opens no actor scope for a caller with no
   GUID user (anonymous, not a Guid or the empty Guid). A public tool that names `Audit` or `AuditDenial` records the
   actor, so with no GUID user it answers a subject that is not a Guid with the same tool error of kind `Validation`; an
   anonymous caller is recorded as the empty Guid. In every refusal nothing runs and no success row is written; what the
   denial audit is handed is under **Refusals the library decides** below. On MCP
   the generated host refuses a private tool before it checks the call's arguments
   (`McpHost.RequiresAuthentication`), so such a caller learns nothing from an argument error. A host that serves MCP
   through its own endpoint (see below) checks arguments in its own order: it puts the same refusal before
   `ValidateShape`.
2. The models. On an authenticated action that has a permission, or whose route names a declared model the model gate
   reads (one that only writes the facts included), REST and the operation call first read every value of the route and
   the query and hold it to its `[ApiParam]` rule: a value that cannot be read, is required and not sent, or that the
   rule refuses, answers `400` before any model, the admission stage or the permission is asked. MCP does the same for
   those arguments. The body comes after the permission.
   REST: the model gate of the route. It reads the id of the token the route names, asks the model's
   question (`Reach`, or the method of the gate the action carries), writes the id into the facts type when the host
   declares one, and asks `ParentOf` for each parent up the chain, writing each parent's id too; a parent that is not
   found refuses the call. A route that names no declared token, and an action that authenticates nobody, run none of
   it. MCP, for a private tool: every id its `[McpAccess]` declarations name is read first (a `Resolved` access is
   turned into the model's id by the model's `Resolve` before that), then each model is asked in the order of the tool's
   `[McpAccess]` attributes as they are written (its `Reach`, or the method of the gate the tool carries for that model)
   and `ParentOf` is asked for each parent right after the question of the model, so a tool whose first `[McpAccess]`
   names a root argument and a later one a child under another root asks the root argument first. A refusal is the tool
   error of kind `Forbidden` with the text `Forbidden`. An id that is not an id of the declared type, or is the empty
   `Guid`, is not a refusal of access: it is a tool error of kind `Validation` that names the argument
   (`<argument> must be a valid guid|int|long`, `<argument> is required` for a required id sent as an empty string, or
   `<argument> must not be empty` for an optional string id sent as one), answered
   before any model is asked. An optional `Guid?` or `int?` id that was sent and
   cannot be read is not an absent one: it is a tool error of kind `Validation` that names it, also before any model is
   asked (an optional `Guid?` with a `Malformed` literal answers that literal). An absent optional argument of a
   `Bound` access asks nothing, but a `Resolved` access always calls `Resolve` (with the empty string for an absent id)
   and a `null` answer refuses, and a parent that is not found refuses. A controller declared
   `SkipResourceGates = true` has no default question on MCP, as on REST (REST runs no gate for it at all): its tool is
   asked no `Reach`. Its ids are still read:
   an id that is empty or malformed is that `Validation` tool error, `Resolve` is still called for a
   `Resolved` access, and `ParentOf` is still asked up the chain when the tool carries a permission, or a gate on that
   model. A gate attribute on such a tool is still asked on MCP (on REST it is an error, `APILITE004` or `APILITE020`),
   for its own model only, and writes the facts; the admission stage is then shown only the arguments of the gated
   model. A private tool needs the service of each model whose method it calls registered, and a tool of a
   `SkipResourceGates` controller needs only the services of the models it resolves, of its gates, of the parents it
   asks for and, for a permission, of the root's `Permission` method. A gate, or a `Bound` or `Resolved` `[McpAccess]`,
   on a tool that authenticates nobody is `APILITE063`. A tool that is not private is asked no model question on either
   surface. The arguments are bound before these questions, so an authenticated caller who lacks the right still gets an
   argument error before `Forbidden`.
3. The admission stage. REST: `IAdmissionStage.AdmitAsync(ctx)`. MCP: the same stage (the bound
   `ApiLiteAdmissionStage`), for every tool, with the `HttpContext` of the request. The stage reads the request's facts:
   REST's hook writes the ids of the model the route names, and of the parents above it, before the stage runs, and the
   MCP wrapper writes the same facts from the model arguments at the same position, after step 2 and before the stage,
   for a private tool that is asked the questions of step 2. A public tool, a tool that names no model, an absent
   optional `Bound` argument and a tool of a `SkipResourceGates` controller with no gate leave the facts empty, as the
   REST routes do. REST has one model per route; an MCP tool may name several, and the stage is then asked once for each
   id that was given, with the facts of that one (the member of another model stays empty), and one refusal refuses the
   call, so no id the tool names is hidden from the stage. A host that declares no facts type is asked the same, with no
   facts to read.
4. The permission. REST: for a route that names a model, the `Permission` method of the root of its chain, asked with
   the root's id (the model's own id for a root, the id `ParentOf` answered for a child); with no `Permission` method,
   or no model on the route, `IAuthorizer.HasPermissionAsync(user, permission)`. False answers `403
   {"error":"Forbidden"}`. MCP: the same question, asked once for each distinct root the tool names, in the order of its
   `[McpAccess]` attributes (an equal root once); one false refuses, with the tool error of kind `Forbidden` and the
   text `Forbidden`. A tool that names no model asks `IAuthorizer` once, and so does a tool whose model arguments are
   all optional `Bound` ones and all absent; a root with no `Permission` method is asked of `IAuthorizer`.

When a stage returns false and has answered nothing (the response has not started, the status is still 200, no
`Content-Length`, nothing in a body that can be inspected), the library answers `403 {"error":"Forbidden"}` on REST and
the `Forbidden` tool error on MCP. When the stage answered (a status such as 401, 429 or 204, or a body), its answer is
left as it is; on MCP the JSON-RPC answer is then empty and nothing is written over the stage's response. A header the
stage set does not count as an answer. `tools/list`, `initialize` and the other methods do not run the stage: only a
tool call does. `tools/list` shows a caller only the tools it may call: a tool that needs a user is hidden from a caller
with none, a permission tool from a caller who does not hold the permission (a question that throws hides the tool), and
a tool bound to a model is shown to any authenticated caller, since the model's question is asked with the id of a call.
A refusal by the stage, by authentication or by permission is a gate refusal: it is never replaced by the tool's `Mask`,
which is for what an action returns. The default stage is registered by `AddApiLite()`; a stage bound with the
`ApiLiteAdmissionStage` build property is a start-up need of every MCP tool, as it is of every REST action, and
`MapApiLite()` names the tool when it is not registered. A host that calls the generated dispatcher without
`MapApiLite()` and registers no stage is open on MCP. More than one gate attribute on a tool is `APILITE021`, as on a
REST action.

`[AuditPermissionDenial]` on an `[McpTool]` files the same row as on REST, through the method of `[assembly:
ApiLiteDenialAudit]`, with the model ids of the chain of the root that refused (a token the chain does not hold is
passed as its default value) and the entity id of the parameter named by `EntityIdRouteParameter` (`Guid.Empty` when
none is named); the entity id must be a required Guid argument of the tool and the tool must name a model whose root has
a `Guid` id, else `APILITE034` is reported, and a host that declares no denial audit service cannot file the row at all
(`APILITE034` on a tool, `APILITE018` on an action). A tool that names several models asks the permission of each root
and files a row for the root that refused, so no root it names is hidden from the audit; the call is refused unless
every root passes. The permission is asked of the root of a chain: a root id that is the empty `Guid` is refused without
asking, and files no permission row (nobody was denied the permission). Where a `ParentOf` or a `Resolve` answered that
id, the refusal is one the library decides (below). Host contract: `IAuthorizer.HasPermissionAsync(userId, permission)` receives no model id, so an
authorizer that grants a permission grants it for every model; a check that depends on the model id is the `Permission`
method of the root model. The user is handed to the authorizer as the authenticator spelt it (`McpCaller.UserId`), as on
REST; a host that does not carry the caller as an `McpCaller` is handed the Guid's own spelling. A `[RequirePermission]`
whose argument is not a string is asked as the empty permission, so an authorizer must deny the empty permission. Every
id is read before the first model is asked, so a bad id anywhere in the list refuses the call before any model is asked
(a `Resolved` access has already called `Resolve`). `[CurrentPat]` does not make a tool private. Attributes are read on
the method and its own class only, on both surfaces: an `[Authorize]` on a base class or an interface does not make a
derived action private.

A success audit is a separate declaration. An `[McpTool]` that names `StampFrom` and `Audit` (`"<entityType> <action>"`)
records its write through the method of `[assembly: ApiLiteWriteAudit]`, which needs a public `Guid` property `Id` on
the row `StampFrom` lands on, and a public property named after the token in Pascal case (its first letter in upper
case), of the model's id type, for each model token it takes (parameters `actor`, `entityType`, `entityId`, `action` and
model tokens, bound by name from the row `StampFrom` lands on): the call is awaited after the outcome is known to be OK
and before the result text is written. A row is filed for an OK outcome only. An exception of the audit method is not
caught: it leaves the call, after the write ran. `Audit` without a declared service, `Audit` without `StampFrom` and
`StampFrom` without `Audit` are `APILITE007` errors.

A private tool needs an `IAuthenticator` or a provider configured for the MCP surface (and an `IAuthorizer` for a
permission that no root answers, and the denial and write audit services for a declared audit) registered, as a REST
action does: `MapApiLite()` refuses to start without them and names the tool. When the registered authenticator finds no
caller, or the providers give a challenge, a failure or no outcome, `/mcp` answers `401` before any tool, public ones
included (a public tool is not open to such a request; a caller the providers passed as anonymous reaches the public
tools only); the wrapper's own `Unauthorized` refusal covers a caller the authenticator named with something that is not
a Guid, and a host that calls the generated dispatcher itself. A host that calls the dispatcher outside a request has no
HTTP context: its admission stage is given an empty one, and a refusal on it is always the `Forbidden` tool error.

Behaviour change: an `[Authorize]` or `[RequirePermission]` action that was an `[McpTool]` used to be reachable over MCP
without authentication or the permission and is now refused; a stage that refused without answering used to leave a REST
request answered `200` with an empty body and is now `403`, and an MCP tool call used to skip the stage altogether. A
private tool that names a model is now asked its question as its REST route is, so a host must register the service of
any model whose method the tool calls (`MapApiLite()` names the tool when it is missing) and a caller that may not reach
the id is refused. The stage of such a tool now sees the ids it names, so a stage that refuses an id refuses the call on
MCP too.

### Refusals the library decides

`McpHost` hands these refusals, which the library decides itself, no check of the application having refused, to the
denial audit:

- a tool call whose caller no provider of the tool's `[Authorize(Scheme = "...")]` list named, an anonymous call
  included;
- a tool call by a caller with no GUID user id, an anonymous one included, of a tool that needs a user: an
  `[Authorize]` or `[RequirePermission]` tool, a tool with a `[CurrentUser]` parameter, or a tool added at run time
  whose access is not public;
- a tool call whose non-nullable `[CurrentPat]` token is not there;
- a call of a `[RequirePermission]` tool where the root of a chain has the empty Guid as its `Guid` id, as a `ParentOf`
  or a `Resolve` may answer it: `Forbidden`, with no permission asked;
- `events/poll`, `events/stream` or `events/subscribe` of an event type that needs a caller, by a caller with no GUID
  user id, and the end of an `events/stream` that such a caller opened before the type came to need one;
- `events/subscribe` or `events/unsubscribe` of a registered event type, whatever its access, by a caller with no user
  id at all (none, a blank one or the empty Guid): a subscription needs one;
- a permission of a tool or an event type added at run time in an application that registers no `IAuthorizer`:
  `Forbidden`, with nobody asked;
- a call with invalid arguments to a tool that the caller's list does not hold, answered as a refusal instead of an
  argument error. The list may hold a tool back on an answer of the application's `IAuthorizer`; the refusal of the
  call is still the library's. One the `IAdmissionStage` answers is the stage's and is not handed over;
- a public tool that records its actor, called by a subject that is not a GUID;
- a generated tool that a host's own endpoint calls itself, past `McpHost`, by a caller with no user id where the tool
  needs one.

The scheme and the no-user refusals of a tool call, and those of `events/subscribe` and `events/unsubscribe` with no
user id at all, are decided before any check of the application is asked, and so are the two wrapper refusals: of a
subject that is not a GUID and of a tool called past `McpHost`. The other refusals of an event type are not: the type's
`Gate` and the `IAdmissionStage` are asked first, and a refusal of theirs is their own and is not handed over. The same
holds for a tool added at run time with no `IAuthorizer`. The `[CurrentPat]` and empty root id refusals are decided after
the tool's gates.

With `[assembly: ApiLiteDenialAudit]` declared by the project of the `McpHost`, its method is awaited before the refusal
is answered: `actor` is the caller's user id, the empty Guid when it has none; `entityType` is `mcp.tool` or
`mcp.event`; `entityId` is the empty Guid; `attempted` is the tool's name or the event type's name; a model token is its
default. What to record, and whether to, is the service's. It is registered in the request's container, so it reads
anything more about the caller from the request. An exception it throws is not caught, and nothing that was refused runs.
At a re-check of an open `events/stream` the method is asked once; when it throws, the stream is still told it was
revoked and ends, and the exception then leaves the request. The stream waits for the method no longer than
`McpOptions.ProgressWriteTimeout`; past that it is told that it was revoked. The method is awaited to its end all the
same, also when the caller has left, so the request, its services and its stream slot last as long as it runs.

Every generated `McpHost` of such a project needs the service, and `MapApiLite()` refuses to start without it, also when
the host declares nothing that is refused this way: a tool or an event type added at run time can be. The refusals reach
the service through `McpHost.ApiLiteRefused`, which the generated host overrides; a host that overrides it itself, or
derives from a class that does, keeps that override. The refusals that are written into the generated tool go to the
declared service either way: `[CurrentPat]`, the empty root id, a subject that is not a GUID at a public tool, and a tool
called past `McpHost`.

No other refusal is handed over:

- one that the application's own code answered, or failed to answer by throwing: a `Gate`, `IAuthorizer`,
  `IAdmissionStage`, a model's `Resolve`, `ParentOf` or gate question, a visibility hook. A denied permission of an
  action with `[AuditPermissionDenial]` is filed by that declaration;
- a webhook subscription that ends at a delivery because the type or its checks no longer admit it: there is no request
  to ask the service in;
- `events/subscribe` or `events/unsubscribe` with no user id of a name that no type has, and `events/unsubscribe` of a
  subscription the caller does not have;
- a refusal for capacity (the stream limits), and one made before a method is read: `Origin` (`403`), authentication
  (`401`), the protocol headers and the content type.

`tools/list` and `events/list` leave entries out and refuse nothing. REST hands over nothing of the above: the only row
it files is the denied permission of `[AuditPermissionDenial]`, and the application's middleware sees the `401`, `400`
and `403` and the endpoint's `AuthorizeAttribute`.

Module initializers run when their assembly is loaded. NativeAOT runs all of them at start-up (the curl suite runs
against the NativeAOT demo in stages 6 and 7, see [the demo image](demo-image.md)); on the JIT runtime an assembly that
declares controllers is registered once the application has touched one of its types, so a host that
keeps controllers in a separate library references a type of it before `MapApiLite()`.

## Serving MCP from your own endpoint

`MapApiLite()` serves `POST /mcp` through `McpHost`. An application that needs its own endpoint (its own
authentication, its own checks before a tool runs, its own handling of a tool's exception) declares a
`[McpToolHost] partial class` that does not derive from `McpHost`, calls the generated `GeneratedCatalogue()`,
`GeneratedOutputSchemas()` and `GeneratedTool(...)` itself (`GeneratedTool` runs the tools with a token that is never cancelled; `GeneratedToolWithToken(..., cancellationToken)` takes the request's token. `GeneratedToolCall` also uses a never-cancelled token), and builds the endpoint from the runtime pieces
`McpHost` is made of:

| Piece | What it does |
| --- | --- |
| `McpJsonRpc.ServeAsync(ctx, answer, onRequestId)` | reads the body; answers `-32700` to a body that is not JSON and `-32600` to one that is not an object; reads the id with `McpRpcId.Read`; routes a notification (no id), ignores its failure and answers `202` unless the HTTP response has already been answered (an admission stage's `401`, `429` and the like), which it leaves as it is; otherwise answers the routed text as `application/json`. `onRequestId` receives the raw id first. |
| `McpJsonRpc.Route(method, id, initialize, toolsList, toolsCall)` | answers `initialize`, `ping`, `notifications/initialized`, `tools/list` and `tools/call`, and `-32601` for any other method. |
| `McpJsonRpc.InitializeResult(name, version, instructions)` | the `initialize` result: protocol version, the tools capability, server name and version, and the optional instructions. |
| `McpToolsListJson.Render(tools, outputSchemas)` | the `tools/list` result: each tool's input schema from its argument specs (a schema node verbatim, otherwise type and hint), and its output schema when one is declared. An output schema that is not valid JSON throws. |
| `McpToolIndex(tools)` | lookup tables over the catalogue (declared names, required arguments, required groups, argument contracts, the argument vocabulary) and the checks before dispatch: `ValidateShape` (`arguments` that is no object, duplicates, unknown names, kinds, required, required groups, in that order) and `ValidateValues` (numbers, maps). Each returns the refusal text or null; `McpArgumentValidation.RefusedBeforeDispatch` renders it. |
| `McpMarkupLeakGate.Validate(tool, declared, arguments, isProse)` | optional: refuses a free-text argument that carries captured tool-call markup (a wrapper element, or a close tag naming a declared argument) outside a code span or fence. The host decides which arguments are free text. |

`McpJsonRpc.ServeAsync` refuses in this order, and a request that is wrong in more than one way gets the earlier answer:
a body that is not JSON, or that holds text that is not valid anywhere in the document (a lone surrogate escape, bytes
that are not UTF-8), is `-32700`; a document that is not an object is `-32600`; a `method` that is present and neither a
string nor `null` is `-32600` with id `null`, for a notification and for a request with an id alike (never `202`), and
so is a repeated `method`, `id` or `params._meta`; an absent or `null` `method` is routed and a request with an id is
answered `-32601`. A request refused by one of the first three is never routed. Last, a `tools/call` that sends
`params`, `name` or `arguments` twice is not routed either: it is answered with a validation tool error that names the
member.

`McpHost.AnswerAsync` refuses a request document that holds text that is not valid (a lone surrogate escape, bytes that
are not UTF-8) with `-32700` before any argument is read, so a host that parsed the request itself is covered, and a
request document that is not a JSON object (an array, a scalar, `null`, a default `JsonElement`) with `-32600`, for
every method and before routing, so it neither dispatches a tool nor answers a result. `AnswerAsync` takes the
`method`, the request and the `id` as the caller's framing read them: it checks none of them against each other and no
`jsonrpc` member, and the framing (`McpJsonRpc.ServeAsync`) is what reads the method and the id from the request. The
public readers that take a `JsonElement` the caller parsed (`McpArgs`, `McpMarkupLeakGate`) read what they are given:
a host that calls them without `AnswerAsync` or `McpJsonRpc.ServeAsync` refuses such a document itself first. No
`McpArgs` reader throws on a JSON value it is given: text that is not valid, a number that is fractional, out of
range or not finite where a whole or finite number is read, and a value nested deeper than 64 levels where any JSON
value is read, cannot be read. `McpArgs.TryReadable(a, name, form, out error)` tells a value that was not sent
(`true`) from one that cannot be read (`false`, with the refusal); `form` is `uuid`, `integer`, `number`, `boolean`,
`string` or `json`. `McpArgs.TryGuidSet` refuses a set with an element that is not a UUID string, and
`McpArgs.TryGuidSetIgnoringUnreadable` skips such an element.

An application's own checks go between these calls; for example a policy check before `ValidateShape`, a check of its
own before `ValidateValues`, and `McpMarkupLeakGate` last, before the generated dispatcher runs the tool.

## MCP eras, discovery, runtime tools and notifications

`McpOptions.Eras` chooses what `POST McpPath` speaks: `Legacy` (revision `2025-06-18`: `initialize`, `ping`,
`tools/list`, `tools/call`), `Modern` (revision `2026-07-28`) or `Both`, the default. A request is modern when the
`MCP-Protocol-Version` header or the `_meta` protocol version of its body is `2026-07-28`; a marker newer than that, or
one of an era that is not enabled, is answered `400` with `-32022` and the supported versions. A request without a modern
marker is served as before.

A modern request carries `MCP-Protocol-Version` and `Mcp-Method`, and `Mcp-Name` where the method names a thing; a
missing or differing header is `400` with `-32020`. An unknown method is `404` with `-32601`, and an unknown tool is
`-32602`. `server/discover` answers the supported versions, the capabilities and the instructions, with `ttlMs`
(`McpOptions.CacheTtl`, 60 seconds by default; zero is allowed) and `cacheScope`.

A modern request with an id also carries, in `params._meta`, `io.modelcontextprotocol/protocolVersion` (a string) and
`io.modelcontextprotocol/clientCapabilities` (an object); without them it is `400` with `-32602`. On the modern era a
body that does not parse (`-32700`) or is no object (`-32600`) is `400` too.

**Origin.** On both eras a request with an `Origin` header that is neither the request's own origin nor listed in
`McpOptions.AllowedOrigins` is answered `403`. An entry is an `http` or `https` origin written `scheme://host[:port]`, or
the literal `null`, and is never a null reference. `X-Forwarded-*` is not read: behind a TLS-terminating proxy configure
ASP.NET forwarded headers or list the public origin. A forged `Host` header with an equal `Origin` passes, so a host on
the open internet needs `AllowedOrigins` against DNS rebinding.

**Changes a legacy client can see.** Four, all decided: the `Origin` rule above; `tools/list` on both eras leaves out
tools the caller could not call, for hosts whose generated tools declare access; a modern marker newer than supported or
naming a disabled era is `400` with `-32022`; `GET` and `DELETE` stay `405` with `Allow: POST`, unchanged. Everything
else on the legacy era is served byte for byte as before.

**Runtime tools.** `IMcpToolRegistry` is an overlay over the generated catalogue: it adds tools, replaces the spec of a
generated tool and removes one. An added tool carries its spec, optionally an output schema, the access it declares
(`McpToolSecurity`: public, authenticated or a permission, and an optional gate) and its handler; a tool that declares no
access is refused. A replaced generated tool carries only the spec and the output schema: its gates and handler stay the
host's. The registry is per process. A handler receives `IMcpProgress` through `McpToolInvocation.Progress`; a generated
action does not report progress.

**The visibility hook.** An `IMcpVisibilityHook` service (several are asked in registration order) receives the tool
names the access rules left and may only remove names. It must decide per name: on `tools/call` it is asked with the one
name, and a tool it removes is refused. While a hook is registered `cacheScope` is `private`. A hook that throws stops
the chain and leaves only the tools open to every caller among those earlier hooks kept; when a hook cannot be built,
none runs and only the tools open to every caller remain. A tool that must stay hidden even then needs an access that is
not public, not a hook alone. An undeclared name answers unknown-tool while a hidden one answers the refusal, so the
name of a protected tool can be probed. A generated host's `Catalogue` must be the same for every caller.

**Change signals.** `IMcpChangeSignal` carries that something changed, and nothing else. The signal is not durable and is
delivered at most once. A host that changes something the registry does not know about publishes `ToolsChanged` itself,
and so does a host that replaces the registry. `Subscribe` takes an `Action<McpSignalKind>`: give it no async lambda. The
handler runs on a pool thread, one call at a time, without the publisher's user or request; more than 64 pending signals
are dropped and counted. Several instances register an `IMcpSignalDistributor` for outbound signals and call
`McpSignalReceiver.Receive` for inbound ones; the host authenticates that bus, applies tool mutations to each instance,
and replays only real differences. Without a distributor a stream on another instance learns of a change when `ttlMs`
ends.

**Listening.** `subscriptions/listen` opens a server-sent event stream; `server/discover` declares `listChanged` only
with a registry and a change signal. Its request id is a string or number of at most 256 characters of raw JSON.
Changes made before the acknowledgement are not replayed: a client calls `tools/list` after it. `McpOptions.MaxStreams`
(100) is one limit for the process and there is no per-caller cap, so one caller can hold every stream slot; beyond the
limit the answer is `503` with `Retry-After`. A client more than `McpOptions.StreamQueueFrames` (64) frames behind is
disconnected. `McpOptions.KeepAlive` (15 seconds) is the interval of keep-alive comments. The library bounds no request
body: the host's limit does.

**Progress.** A `tools/call` with a `progressToken`, an event-stream `Accept` and a scalar id reserves one stream slot
before the handler runs, so it is refused `503` while all slots are taken. The stream opens at the first accepted report.
Reports are increasing and at most one per `McpOptions.ProgressMinInterval` (100 ms); a message is cut at 4096
characters. `McpOptions.ProgressWriteTimeout` (10 seconds) bounds each blocked write; a response-body wrapper of the
host must honour cancellation and abort for that bound to hold.

**Events.** Poll, push and webhook delivery of the application's events: see [MCP events](mcp-events.md).

## Errors

An action returning `Outcome<T>` is answered by `ApiLiteApiHelpers.ToResult`. With the `ApiHelpers` the runtime ships
(the default binding; a host can bind its own) an OK outcome is answered with its value and its `OkStatusCode`, and an
error with the status of its kind and the body `{"error": "<message>"}`. The kinds (`OutcomeErrorKind`) and the
factories of `Outcome<T>`:

| Factory | Kind | Status |
| --- | --- | --- |
| `Ok(value)` | none | `200` |
| `Created(value)` | none | `201` |
| `Invalid(message)` | `Validation` | `400` |
| `Forbidden(message)` | `Forbidden` | `403` |
| `NotFound(message)` | `NotFound` | `404` |
| `Conflict(message)` | `Conflict` | `409` |

`Fail(OutcomeError)` carries an `OutcomeError` made with `OutcomeError.Validation`, `Forbidden`, `NotFound` or
`Conflict`; the status is the one of its kind, as above (`ApiHelpers.StatusOf`). The generated gates answer `401`
(`Unauthorized()`) and `403` (`Forbidden()`) of the same binding in the same body shape. Refusals the generated code
writes itself (a body that is not JSON, a declared constraint that failed, a validator that refused) answer `400` with
that shape too.
