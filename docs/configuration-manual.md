# Configuration manual

The settings of Neemle.ApiLite with their defaults: the MSBuild properties, the environment variables, the assembly
metadata, the members of the attributes that take any, the runtime options, the MCP and OpenAPI surface, the two JSON
paths, the diagnostics and the version of the package. An attribute with no member to set is not listed here; the list
of attributes is in [concepts](concepts.md). Installing the package is the
[installation manual](installation-manual.md); working on it is the [development manual](development-manual.md). The
per-property reasoning is in [build properties](build-properties.md).

## Where a setting lives

- MSBuild property: read by the generators, through the compiler's analyzer config, and by the package targets. Set in
  the project file, a `Directory.Build.props`, or with `-p:`.
- Assembly metadata, `[assembly: AssemblyMetadata(key, value)]`, and the assembly attribute
  `[assembly: ApiRoutePrefix]`: read by the generators.
- Attribute members on the controller, action, parameter and property declarations: read by the generators.
- `ApiLiteOptions`: read by the application at run time, set with `AddApiLite(options => ...)`.
- Registered services: read by the application at run time, set in the dependency injection container.

An MSBuild property that the generators read reaches the compiler through `CompilerVisibleProperty` items of
`buildTransitive/Neemle.ApiLite.props`; the package makes it visible to the generators and a value that is empty or
blank means the default. Under `ApiLitePreCompile=true` the target hands the same properties to the runner.

## Build properties

These are set in the project that references the package.

### Types the generated code names

Each names a type or static class the generated code calls. The default is a type the runtime ships, except
`ApiLiteResolvableKinds`, whose default names a class the library does not ship, so a project with no `ApiLite*`
property compiles unless a tool declares a `Resolved` access.

- `ApiLiteApiHelpers`, default `Neemle.ApiLite.ApiHelpers`: the static class with `Unauthorized()`, `Forbidden()` and
  `ToResult<T>(Outcome<T>, Func<T?, IResult>)`.
- `ApiLiteAdmissionStage`, default `Neemle.ApiLite.IAdmissionStage`: the admission stage; `AddApiLite()` registers
  `OpenAdmissionStage` for the default.
- `ApiLiteResolvableKinds`, default `Neemle.ApiLite.ResolvableKinds`: a static class of the host whose string constants
  are the kinds `[McpAccess(McpAccessClass.Resolved, Kind = ...)]` may name; the library ships none.
- `ApiLiteOutcome`, default `Neemle.ApiLite.Outcome<T>`, and `ApiLiteOutcomeErrorKind`, default
  `Neemle.ApiLite.OutcomeErrorKind`: your own result type, the two together.
- `ApiLiteClearable`, default `Neemle.ApiLite.Clearable<T>`, and `ApiLiteStrictNumeric`, default
  `Neemle.ApiLite.StrictNumeric<T>`: the argument types of MCP tools.
- `ApiLiteMcpWire` (`Neemle.ApiLite.McpWire`), `ApiLiteMcpArgs` (`Neemle.ApiLite.McpArgs`),
  `ApiLiteMcpArgumentValidation` (`Neemle.ApiLite.McpArgumentValidation`), `ApiLiteMcpToolSpec`
  (`Neemle.ApiLite.McpToolSpec`) and `ApiLiteMcpToolArgumentSpec` (`Neemle.ApiLite.McpToolArgumentSpec`): the MCP
  writers, binders, checks and catalogue types.

### Hooks

- `ApiLiteActorEnter`, default none: the expression called with the user id when the data layer opens a per-user scope,
  for example `global::My.Db.EnterUser`.
- `ApiLiteUniqueViolationCatch`, default none: a `catch (...) when (...)` clause; a duplicate it catches is answered
  `409` with `{"error":"a record with these values already exists"}`. `none` is the value that means off, and it is the
  default of both hooks. A value that is empty or blank is the default.

### JSON

- `ApiLiteJson`, default `jsonlite`: the JSON path, `jsonlite` or `stj` ([below](#the-two-json-paths)). Any other value
  reports `APILITE029` and the `jsonlite` path is used.
- `JsonLiteRootAttributes`, `JsonLiteNaming`, `JsonLiteEnumStyle`, `JsonLiteNameAttributes`,
  `JsonLiteIgnoreAttributes` and `JsonLiteStringEnumAttributes`: properties of the embedded json.lite emitter, passed
  through as json.lite documents them (its defaults apply when they are empty). `JsonLiteRootAttributes` adds codec
  roots, and `JsonLiteIgnoreAttributes` adds ignore attributes, read after json.lite's own and `System.Text.Json`'s and
  before `WireIgnore`. Both also decide what the `APILITE031` comparison lists ([peer generators](peer-generators.md)).
- `JsonLiteEmbedded`: set to `true` by the package wherever the generators run and `ApiLiteRuntimeOnly` is not `true`,
  so that json.lite's own generator stands down. Leave it alone.

### Validation

- `ApiLitePublishValidation`, default `false`: `true` or `false`. `true` asks that the schema keywords of `[Email]`,
  `[MinLength]` and `[MaxLength]` be published in the OpenAPI body schema and in the `tools/list` argument schema too,
  beside the keywords of the other rules, which both publish either way. Any other value reports
  `APILITE046` and `false` is used.
- `ApiLiteValidationErrors`, default `first`: `first` or `list`. `list` asks for every failed rule in the answer: a
  REST body refusal keeps `error` as the first message and adds `errors`, one `field`, `code` and `message` per entry,
  at most 100, with `"truncated":true` when some were left out. Members whose paths read the same count as one entry,
  and `truncated` may then be left out. The entries are the failed declarative rules of the body and, after them, its
  missing required members with the code `required` (which ones REST and MCP list is under **Unreadable values**
  below); route, query and `[ApiParam]` refusals carry no `errors`. A `[Check]` or `[Valid]` that follows another rule
  of its member is skipped when an earlier rule of that member failed. An MCP tool error keeps the first message as its
  text and adds `errors` to its envelope, for the first body parameter that fails; there `field` starts with the
  argument name the client sent, also where the tool renames the member. Any other value reports `APILITE046` and
  `first` is used.
- For both of these, spaces around a value are ignored, and a property that is empty or blank is its default.

### Switches

- `ApiLiteRuntimeOnly`, default not set: `true` keeps the generators out of this project; it gets the runtime types
  only. The package also removes its analyzers from a project that reaches it through another project.
- `ApiLitePreCompile`, default not set: `true`, in any case and with spaces around it, runs the generators with the
  packaged runner before the compiler. `yes` and `on` do not turn it on. It is an MSBuild property only: stated in a
  `.globalconfig` or `.editorconfig` it fails the build with `PRECOMPILE007`.
- `ApiLitePreCompileOutputPath`, default `obj/<configuration>/<tfm>/generated/Neemle.ApiLite.Generator/`: where the
  runner writes. With the mode on the runner deletes files in it that it did not write.
- `ApiLitePreCompileBefore`, default `NeemleRewrite;CoreCompile`: the targets the pre-compile target runs before. An
  empty value means the default.
- `GenerateMSBuildEditorConfigFile`, the SDK's own property: leave it unset or `true`. Any other value fails the build
  with `PRECOMPILE008` in a project where the generators run.

### Environment

- `APILITE_RUNNER_PROBE`: directories the pre-compile runner probes for the compiler, Composer and the generator,
  separated by the platform path separator, for a run by hand ([pre-compile mode](precompile.md)).
- `APILITE_TEST_SUBPROCESS_TIMEOUT_SECONDS`: the deadline of a process a test starts, a whole number from 1 to 900;
  unset or empty means 180. `compose.yml` forwards it from the caller's environment into the test container.
- `APILITE_TEST_IMAGE`, `HOST_UID` and `HOST_GID`: set by `docker/test/run.sh` for `compose.yml` (the image name
  `apilite-test:local`, and the calling user's ids); `compose.yml` refuses to start without them, so they are not for
  the caller to set.

### Repository-only properties

The repository's own `Directory.Build.props` sets properties that are not for a consuming project:

- `ApiLiteVersion`, `ApiLiteComposerVersion`, `ApiLiteRoslynVersion` and `ApiLiteJsonLiteVersion`: the version of the
  package and the pinned versions of its three dependencies ([versioning](#versioning)).
- `ApiLiteOnCi`: `true` when the environment variable `GITHUB_ACTIONS` or `CI` is `true`, and then
  `ContinuousIntegrationBuild` is `true`.
- `TreatWarningsAsErrors` is on; `NU1901` to `NU1904` are exempt, and `CS8785`, `IL2026` and `IL3050` are errors.
  `InvariantGlobalization` and `IsAotCompatible` are on, and a Release build maps source paths to `/_/`.
- `PackageOutputPath` (`src/Packaging.props`), default `artifacts/` of the repository.

## Assembly metadata and attributes

- `[assembly: ApiRoutePrefix("/internal/v2")]`: the global route prefix for every opted-in controller of the assembly;
  `/api/v1` when none is declared. A controller opts in with a non-empty `[ApiController]` prefix or `Versioned = true`.
- `[assembly: AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "a\nb")]`: the permission names, separated by a
  newline, that need no model and are exempt from `APILITE019`. Read from the project and its references and honoured
  only when stated exactly once among them ([diagnostics](diagnostics.md#apilite019-permissions-that-need-no-model)).
- `[assembly: AssemblyMetadata("Neemle.ApiLite.McpMapProse", "...")]` and
  `[assembly: AssemblyMetadata("Neemle.ApiLite.OpenApiMapProse", "...")]`: the first sentence a `[McpConfiguredMap]`
  container publishes in the MCP schemas and in OpenAPI. The assembly's own value wins; otherwise the value stated by
  the referenced assemblies is used when exactly one distinct value is stated among them; otherwise the library's
  neutral sentence is published. A blank value counts as not stated. See [dynamic fields](dynamic-fields.md).

`[ApiController]` takes `prefix` (default empty), `Versioned` (default `false`) and `SkipResourceGates` (default
`false`, which runs the model gates; `true` makes the generator run no model gate on that controller). The verb
attributes `[Get]`, `[Post]`, `[Put]` and `[Delete]` take the route.

**Route parameters.** A parameter named like a placeholder of the route template is read from the route. A `string` is
the text of the placeholder. A `Guid`, `bool`, `int`, `long`, `double`, `float`, `decimal`, `DateTime` or `DateOnly` is
parsed with the rules of a query parameter of that type (culture-independent): a value that does not parse answers `400`
with `{"error":"route parameter 'id' must be a valid int"}` and the action does not run. The nullable form of the same
types is `null` only for an absent or empty value; see **Unreadable values** below. The route placeholder of a declared
model whose id is a `Guid`, an `int` or a `long` answers the same `400`, before the model is asked anything. The OpenAPI
document states the type of the parameter: `integer` for `int` and `long`, `boolean`, `number` for `double`, `float` and
`decimal`, and `string` otherwise. Any other type (an enum, a type of your own) does not compile: read it as a `string`
and convert it in the action.

**Route and query values and permission.** A route or query value that cannot be read as its type, that is required and
not sent, or that its `[ApiParam]` rule refuses, answers `400` before the application's permission check is asked: a
caller who lacks the right gets the same `400`, with or without a denial audit. Authentication stays first (`401`). On
REST and the operation call this holds for an authenticated action that has a permission, or whose route names a
declared model the model gate reads (one that only writes the facts included), and such values are read before the
admission stage too; any other action reads them after the admission stage. An MCP tool judges the arguments of its
route, and the query arguments of a tool that asks a model or a permission, before those questions. The request body is
read and judged after the permission check.

**Declared defaults.** A route, query or MCP argument that is not sent takes the default its parameter declares, a
constant included (`int? page = 5`, `int size = Paging.Size`, `bool flag = true`): on REST, on the MCP tool and on the
operation call alike. Such a query or MCP argument is not required, and the OpenAPI document and `tools/list` say so,
unless the tool itself names the argument in `Required` or `RequiredGroups`, which keeps that demand; a route segment
stays `required` in the OpenAPI document, as OpenAPI demands of a path parameter. A value that is sent is the one bound;
one that cannot be read is refused and is not replaced by the default. For a number, a boolean, a date or an id an empty
value counts as not sent; a `string` takes an empty text that a query or an argument sends. An empty route value handed
to the operation call is refused, not defaulted, where the route template requires the segment or constrains it
(`{id:int?}`), as REST's router would not route it. A default of `null` changes nothing, and a list keeps being empty
when none is sent. The `[ApiParam]` rules of a route, query or MCP argument judge what was sent, not the default. An MCP
argument that a model is asked about is asked about with the default it takes; `tools/list` still publishes it optional.

**Unreadable values.** A value that is sent and cannot be read is refused; it is never taken for a value that was not
sent, and the action does not run. A `double` or a `float` is read only when it is finite: `NaN`, `Infinity`,
`-Infinity` and a number that overflows (`1e999`) cannot be read. A number is written with `.` as its decimal point and
no group separator: `1,5` and `1,000` do not parse, on REST as on MCP, and neither does a `double`, `float` or `decimal`
query parameter sent twice (`?d=1&d=2`).

- REST, a repeated query key: a parameter that takes one value answers `400` when its key is sent more than once, a
  `string` included (`{"error":"s was supplied more than once and takes a single value. ..."}`). A value that does not
  parse once the occurrences are joined answers its parse refusal instead. A list parameter takes every occurrence.
- REST, body charset: both JSON modes read the body in the declared charset, quoted or not, and answer `400` to one they
  cannot read. The default mode also takes `utf8`. `POST McpPath` reads its body the same way and answers a charset it
  cannot read, or bytes outside it, as a `-32700` parse error.
- REST, body: a member sent twice, at any depth, answers `400 {"error":"invalid JSON body"}` in both JSON modes.
- REST, body: a number read into an enum that the enum does not define answers `400 {"error":"invalid JSON body"}` in
  both JSON modes; a `[Flags]` enum takes any combination of its members.
- Dates: a `DateTime` or `DateOnly` route or query value, and a `DateTime?` MCP argument, write the year, the month and
  the day. A text that leaves one out is refused, never completed from the server's clock.
- REST, body: unreadable content anywhere in a body, in a member the type declares or not, answers
  `400 {"error":"invalid JSON body"}` in both JSON modes: a lone surrogate in any value or member name, bytes not valid
  in the declared charset (UTF-8 when none is declared) and a number that overflows a `double`. So does a `double` or
  `float` member, element or dictionary value that overflows (`1e999`, `1e39` into a `float`). A well-formed member the
  type does not declare is skipped.
- REST, body under `ApiLiteJson=stj`: the whole body is checked before it is read, a charset the runtime does not know
  answers `400 {"error":"request body must be JSON"}`, the body is read no deeper than the context allows, and a member
  the serializer cannot read (no converter for its type) or one that throws while its value is set answers
  `400 {"error":"invalid JSON body"}`.
- REST, body: a required member left out answers `400 {"error":"<path> is required"}`, and JSON `null` for a member, a
  list element or a dictionary value whose type has no null answers `400 {"error":"<path> must not be null"}`; the
  path is in wire names with indexes (`lines[1].sku`). A member is required when it is non-nullable and has no value
  of its own to keep, value types included, or is marked `required`, `[JsonRequired]` or `[JsonLiteRequired]`. A
  value of its own is a constructor parameter default, an initializer, or, for a settable member, an assignment the
  constructor makes in its own body; `null!` and `default!` are no value. A value the constructor only gets through
  `: this(...)`, or one of several base constructors assigns, is not seen: such a member stays required. Nullable
  members, nullable-oblivious references, `Optional<T>`, `Clearable<T>`, `StrictNumeric<T>` and any-JSON members may
  be left out. JSON `null` stays a value for an element of a list or dictionary of any-JSON or of those wrappers,
  and for a key of a `[McpConfiguredMap]` container. Under `ApiLiteJson=stj` nothing is asked of a type that has its
  own converter, on the type or typed in the context's `Converters`; a `JsonConverterFactory` listed there is not
  asked which types it converts. A member of a referenced assembly's type is required only when marked, or when a
  constructor parameter with no default binds it. A known limit: the codec of the default JSON path sets every
  `init` member, so there a left-out one would lose its initializer and is refused as required instead (send the
  member); `ApiLiteJson=stj` keeps the declared default. The fix belongs in `Neemle.JsonLite`. A rule of the type
  that refuses answers first, with its own text. With `ApiLiteValidationErrors=list` every missing or `null` member is
  an entry of `errors` with the code `required`, after the errors of the rules; a field a rule has already reported
  keeps the rule's entry. MCP does the same for the required body lists below, and for a top-level member marked
  `required` that may be `null`, naming it by the argument the call would send.
- MCP, required body members: a non-nullable list member of a body that is left out, or sent as `null`, answers the
  same text as a tool error of kind `Validation`, after the rules of the body; `tools/list` marks it `required`, and
  an empty list is taken. A member marked `required` (`[JsonRequired]`) that may be `null` answers `<path> is required`
  when a call leaves it out, at any depth, and takes `null` (a top-level list of strings takes `[]` too);
  `tools/list` marks a top-level one of a single name `required`. The other members are refused where they are
  bound. A list that is an action parameter of
  its own is not covered: left out, it is still `null`. The OpenAPI document lists every required member of a body
  type in `required`. The strings of a body's string list reach the action as sent, untrimmed; a blank one is
  refused.
- REST, route and query: a non-empty value that does not parse for a nullable typed parameter answers `400` with
  `{"error":"route parameter 'id' must be a valid int"}` or `{"error":"query parameter 'size' must be a valid int"}`. An
  absent or empty value is `null`, or the declared default of the parameter. A `string?` takes any text.
- MCP, arguments: an optional `Guid?`, `int?` or `double?` argument that cannot be read answers a tool error that names
  it (an optional `Guid?` with a `Malformed` literal answers that literal). An absent, JSON `null` or empty argument is
  `null`, or the declared default of the parameter. A required id, number or date sent as an empty string (required by its type, by `Required` or by
  `RequiredGroups`) answers a `Validation` tool error `<name> is required` and nothing runs. A `string` or `bool` argument of the wrong JSON kind is refused before dispatch, as before. An optional
  `JsonLiteValue?` argument nested deeper than 64 levels answers a tool error that names it.
- MCP, a required `Guid`, `int`, `double` or `JsonLiteValue` argument that cannot be read answers a tool error of kind
  `Validation` that names it (`id must be a valid guid`), or its `Malformed` literal when it declares one. So does an id
  a model is asked about that is empty, unreadable or `Guid.Empty`. Neither answers `Forbidden` or the `Mask`.
- MCP, a `JsonLiteValue` argument that holds an object with a repeated member, or a number that overflows a `double`,
  is refused like any other argument that cannot be read.
- MCP, `arguments` itself: it is a JSON object. Any other JSON value answers a tool error, also for a tool that needs
  no argument; absent and `null` mean no arguments.
- MCP, the call itself: a `tools/call` that sends `params`, `name` or `arguments` twice answers a tool error that names
  the member (`'arguments' appears more than once. ...`) and no tool runs. A host that parses the request itself and
  calls `McpHost.AnswerAsync` without the `McpJsonRpc` framing is not covered.
- MCP, the request: a repeated `method`, `id` or `params._meta` is `-32600` Invalid Request. Malformed
  `subscriptions/listen` and `events/list` parameters are `-32602` Invalid params (`400`): `params` and
  `notifications` are objects, `toolsListChanged` is a boolean, `cursor` is a string.
- MCP, two spellings of one argument (`Arguments = ["id = id | thingId"]`): sending both with different values answers a
  tool error and no tool runs. A record in a list argument that has a member it does not declare is refused naming its
  path.
- MCP, records in a list argument: an optional `Guid?`, `int?`, `double?`, `bool?`, `string?` or `JsonLiteValue?`
  member that holds a value of the wrong JSON kind, or one that cannot be read, answers a tool error that names the
  member by its path (`lines[0].extra must be a whole number; got 1.5. ...`). An absent or JSON `null` member is `null`,
  and so is an empty string for any of these types but `string?` and `JsonLiteValue?`, which keep it. A record that
  sends a member twice answers a tool error that names it (`lines[0].count appears more than once. ...`).
- MCP, a set of strings that is an action parameter: the strings reach the action as sent, untrimmed; a blank one is
  refused.
- MCP, a set of `Guid`: every element is a UUID string. Any other element, JSON `null` and `""` included, answers a tool
  error that names it (`ids[1] must be a UUID; ...`).

**Body parameters.** A body parameter may be a class, a struct (`record struct Point(int X)`), a collection or an array.
A struct body is never `null`: an empty body, text that is not JSON and a JSON `null` answer `400`. Under
`ApiLiteJson=stj` the `JsonSerializerContext` of the application must list the body type, and its entry is the name
System.Text.Json gives it: `Item[]` is `ItemArray`, `List<List<Item>>` is `ListListItem`, `Dictionary<string, Item>` is
`DictionaryStringItem`.

`[ApiParam(description)]` on an action parameter or a body property takes these members. None is set by default, and a
member left out states no constraint (`Single` is `false`, the type members are null, the text and number members are
unset):

- `Single`: at most one occurrence of an `IReadOnlyList<string>` query parameter.
- `Values`, `MinLength`, `MaxLength` and `Format`: constraints on a text parameter. `Format` is one of `uuid`, `date`
  and `date-time`. A route token is a text parameter only when the action receives it as a `string` or a `string?`.
- `ValuesFrom` (an enum type): the member names are published as the set of a text parameter's schema. It checks
  nothing.
- `Minimum`, `Maximum`: the range of a numeric parameter. On a route token received as a number they are refused
  (`APILITE012`).
- `NumbersFrom` (a type that holds whole-number constants): supplies the `{Name}` placeholders of the description. It
  constrains nothing.

A constraint the parameter's type cannot honour is `APILITE012`. `[AuditPermissionDenial(entityType, attempted)]` takes
`EntityIdRouteParameter`, and `[McpConfiguredMap]` takes `AllowsStringArrayValues` and `AllowsObjectValues` (both
`false`). `[WireIgnore]` takes `Condition`, default `Always`; the others are `Never`, `WhenWritingDefault` and
`WhenWritingNull`.

## Runtime options and services

`AddApiLite(Action<ApiLiteOptions>? configure = null)` registers one `ApiLiteOptions` and, unless one is registered,
`OpenAdmissionStage` as `IAdmissionStage`. The options and their defaults:

- `Title` (`API`): the OpenAPI `info.title`.
- `Version` (`1.0.0`): the OpenAPI `info.version` and the `version` of the MCP `serverInfo`.
- `OpenApiPath` (`/openapi.json`): where `GET` serves the document.
- `McpPath` (`/mcp`): where `POST` serves MCP, when an MCP host is registered.
- `PublicBaseUrl` (none): the externally visible base URL, with any prefix a reverse proxy or path base puts in front of
  `McpPath` (do not repeat that prefix in `McpPath`); it is never taken from request headers. It is required when an MCP
  provider is marked `AsResourceServer()`, is `oauth2` or `openIdConnect`, or has `ResourceMetadata`. `MapApiLite()`
  then refuses to start when it is missing, is not an absolute `https` URL (`http` is taken for `localhost`, `127.0.0.1`
  and `[::1]`), carries userinfo, a query or a fragment, or has a non-ASCII host, and when its path or `McpPath` has a
  character outside `A-Z a-z 0-9 - . _ ~` in a segment, an empty inner segment, or (`McpPath` only) a `.` or `..`
  segment or a leading `~`.
- `McpServerName` (`api`): the MCP `serverInfo.name`.
- `McpInstructions` (none): the MCP `instructions`; left out of `initialize` while it is null.
- `ResponseHeaders` (empty): headers `MapApiLite()` puts on the answers of the endpoints it maps, see
  [Response headers](#response-headers).

The application registers what it needs, and `MapApiLite()` refuses to start naming any service an action or controller
needs that is missing: `IAuthenticator` for an `[Authorize]` action, the service class of every model whose method a
route or a tool calls, `IAuthorizer` for a permission check that no root `Permission` method answers, the service of
`[assembly: ApiLiteDenialAudit]` when an action audits denials and for every generated `McpHost` of a project that
declares it, the service of `[assembly: ApiLiteWriteAudit]` for a
tool that names `Audit`, and every controller constructor dependency. The library ships none of these services but an
internal `IAuthenticator` facade. `AddApiLite()` registers an internal `IAuthenticator` only when the host registered
none, and it answers only from the providers configured with `options.Auth`; at start-up it counts as none. An action or
tool that needs authentication is refused unless the host registered an `IAuthenticator` or a provider is configured for
that surface (`options.Auth.Rest` or `options.Auth.Mcp`), and a registered `IAuthenticator` serves a surface only while
no surface is configured, or after `UseRegisteredAuthenticator()` on it.

Four defaults decide who is let in, and none of them adds a check of its own:

- **Who is the caller of `POST McpPath`.** In a host that configures no surface with `options.Auth`, the registered
  `IAuthenticator` is asked for every call and a call without a caller is answered `401`; with none registered the
  caller is anonymous (the dispatcher receives an empty `Guid`) and the call is answered. Once a surface is configured,
  the providers of that surface decide instead: an authenticated outcome is the caller, every provider passing makes an
  anonymous caller (the dispatcher receives an empty `Guid`), and a challenge, a failure or no outcome is answered
  `401`; the registered `IAuthenticator` is then reached only through `UseRegisteredAuthenticator()`. `MapApiLite()`
  refuses to start when an action or tool needs an `IAuthenticator` and the surface it is served on has no provider, and
  either the host registered none or it registered one and some surface is configured.
- **`OpenAdmissionStage`.** The default `IAdmissionStage` returns `true` for every request. It runs after the model gate
  and before the permission check, so with the default no request is refused at that point. Register your own
  `IAdmissionStage` to add a check there.
- **`SkipResourceGates = true`.** The generator runs no model gate on that controller, so its routes ask no model
  question, whatever they carry; the action must authorize for itself. A gate attribute and a permission that needs a
  model are refused on its REST actions (`APILITE004`, `APILITE020`, `APILITE019`); an `[McpTool]` of the controller
  with a gate or `[RequirePermission]` builds and is asked
  ([concepts](concepts.md#security-and-admission-rest-and-mcp)).
- **A host that declares no model.** Nothing is gated by a model: no route token is read, no MCP tool needs an access
  declaration, and an action is as open as its `[Authorize]` and `[RequirePermission]` make it.

## Response headers

`options.ResponseHeaders` is a name to value map, names compared without case. It is empty by default, and the library
then adds no header of its own. It is read once, when `MapApiLite()` maps the endpoints. For example:

```csharp
services.AddApiLite(o => o.ResponseHeaders["X-Content-Type-Options"] = "nosniff");
```

- **Where they are written.** On every answer of the generated REST endpoints, the OpenAPI document, `POST McpPath`
  and the protected-resource metadata, refusals included. They are sent to anonymous callers too, so put nothing in a
  value that such a caller may not read.
- **Where they are not.** On an endpoint the application maps itself, and on an answer routing gives before any of
  those endpoints is reached (`404`, `405`). Use the application's own middleware for those.
- **Collisions.** A header the answer already carries under the same name is kept as it is; the configured value is not
  added to it.
- **Refused entries.** `MapApiLite()` refuses to start, maps nothing and names the header (not its value) when a name is
  not an HTTP token; when it is `Content-Type`, `Content-Length`, `Content-Encoding`, `Transfer-Encoding`, `Trailer`,
  `TE`, `Connection`, `Keep-Alive`, `Upgrade`, `WWW-Authenticate` or `Retry-After`, in any case; or when a value is
  empty, starts or ends with a space or a tab, or holds anything but tab and visible ASCII.
- **CORS.** This is no CORS policy and answers no preflight. Configure CORS with ASP.NET Core's own.

## OpenAPI

`MapApiLite()` serves one OpenAPI `3.0.3` document at `OpenApiPath`, assembled from every generated module's fragments,
with `Title` and `Version` as its `info`. An application that composes its own document uses `OpenApiDocument.Compose`
(an `OpenApiInfo` and the security schemes around merged paths and schemas), `Merge`, `ConfiguredMapPoints` and
`ExpandConfiguredMaps`. The settings that change what the generator writes are the build properties and attributes
above (`[ApiParam]`, the route prefix, the model declarations, the JSON path, the configured-map prose) and the naming,
enum and ignore settings of the codec.

**Body schemas.** A request body is documented as the server reads it. An object is a reference to a component that
lists the members that the codec can assign, of the type and its base types, under the names the codec reads (a name
attribute, else the `JsonLiteNaming` form), without the members an ignore attribute leaves out. A member is one the
codec can assign when it has a public setter or `init` accessor (on the property or on the one it overrides), or the one
constructor the codec calls has a parameter of its name and type; under `stj` a `[JsonInclude]` property is read through
a setter of any accessibility. The codec calls the constructor marked `[JsonConstructor]` (and, under json.lite,
`[JsonLiteConstructor]`) whatever its accessibility, as long as the generated code can reach it (public; internal or
protected internal in the assembly of the host or in one that grants it access with `InternalsVisibleTo`); a body type
with two marked constructors has none. Without a mark it calls the public constructor with no parameters, else the only
public constructor (a record's copy constructor is not counted). A constructor the codec does not call binds nothing: a
get-only property is written and never read then, so it is not listed. `[Validation.Required]` members are listed in
`required`. An array or collection is `array` with `items`, and a dictionary is `object` with `additionalProperties`;
such a body is written in `requestBody` itself. An enum is `string` where the codec writes names
(`JsonLiteEnumStyle=String`, a string-enum attribute or converter) and `integer` elsewhere; a
`JsonNumberEnumConverter<TEnum>` on the enum changes neither. An interface, a type with a custom converter, any-JSON
values and other types of the `System` and `Microsoft` namespaces are `{}`. The walk of a body describes 64 levels (the
body type is the first; a member type, an array or list item and a dictionary value are one level below the type that
holds them) and at most 2000 distinct types of one controller; where it stops it writes `{}` and reports
[APILITE066](diagnostics.md#apilite066-a-request-body-nested-too-deep), which refuses the build. A type that holds
itself with a deeper type argument at each step (`record Node<T>(Node<List<T>> Next)` as `Node<int>`) never ends and is
always reported; a chain of distinct types is reported when it is deeper than 64 levels. json.lite also refuses a path
of more than 64 closed types of its own (`JSONLITE001`; the type of the last member counts when the codec has not met it
earlier, so such a chain of 64 records is refused under json.lite and builds under `stj`). No `nullable`, `format`, enum
value list or validation keyword is written for a member. A `[McpConfiguredMap]` container below the top level of a body
is refused (`APILITE017`) in every nested type declared in source that the walk describes, 64 levels and 2000 distinct
types; one inside a type of a referenced assembly is not seen (see the
[limits](dynamic-fields.md#limits)).

Under `ApiLiteJson=stj` the names and enum form follow the `[JsonSourceGenerationOptions]` of the application's
`JsonSerializerContext`: `PropertyNamingPolicy`, else camel case for `JsonSerializerDefaults.Web`, else the declared
names; `UseStringEnumConverter` makes every enum a `string`. Without a context the names are camel case. Public fields
are members when they carry `[JsonInclude]` or the context sets `IncludeFields`, and a `[JsonExtensionData]` member is
left out. A `JsonConverterFactory` of your own apart, converters apply in the order of System.Text.Json: a
`[JsonConverter]` on the member, then the first of the context's `Converters` that handles the type, then a
`[JsonConverter]` on the type, then `UseStringEnumConverter`. A converter that derives from `JsonConverter<T>` makes
`T` `{}`; `JsonStringEnumConverter` makes every enum a `string`, `JsonStringEnumConverter<TEnum>` makes `TEnum` a
`string` and `JsonNumberEnumConverter<TEnum>`, listed or as an attribute, makes it an `integer`. A listed converter of
`T` also reads `T?` unless one of `T?` is listed, and a converter of `T?` does not read `T`.

What a factory of your own converts is not known at build time, so it takes no part in that order: it is taken to
convert `Optional<T>`, `Clearable<T>` and `StrictNumeric<T>`, and an enum that it converts is still documented from the
converters, attributes and option around it. With such a factory those three are documented as `T`. Without one,
`Optional<T>` is the object with `IsPresent` and `Value` that System.Text.Json reads, and `Clearable<T>` and
`StrictNumeric<T>` are `object` with no member, because the server keeps nothing that is sent in them.
`ConfiguredFieldMap` and `FieldObjectValue` are `{}`, and so is `McpFragmentValue<T>` without such a factory:
System.Text.Json reads no value of them without a converter. A converter added to the options at run time is not known
at build time either: any other type is documented from its declaration.

**Paths.** `MapApiLite()` and `Merge` join the path items of one path into one: an item that repeats a method or another
member of that path, or carries `parameters`, `servers` or `$ref`, is written under `<path>#2`, `#3` and so on. Two
keys are one path when they differ only in parameter names (`pets/{id}` and `pets/{name}`): the key written first is
used, and the `path` parameters of an item that arrives under other names take the names of that key, by position. The
generator applies the same rules within one assembly, so two actions with one method on one path are both documented,
the later one under `<path>#2`. Paths fragments must be joined with `Merge`; a hand concatenation can repeat a key.

**Schema names.** A body type is published under its simple name. Types of one assembly that share a simple name are
ordered by their full name, body types before the types nested in them: the first keeps the name, the others are
published as `Name_2`, `Name_3`, skipping a name that a type of the assembly has. When two assemblies state one name,
`MapApiLite()` writes schemas once that are identical down to the types they refer to, and publishes a differing one
under the next free `Name_2`, `Name_3`, in registration order, with the references of its assembly rewritten. `Merge`
writes a member that is no path and is stated again with the same value once, but it never renames: a host that composes
its own document from several assemblies gives differing body types different names.

## MCP

`MapApiLite()` serves `POST McpPath` for the one registered `[McpToolHost]` class that derives from `McpHost` and has a
public parameterless constructor (more than one host refuses to start). The protocol version it answers is the
constant `McpJsonRpc.ProtocolVersion` of the runtime; it is the wire version of the current source and may change.
The host class decides:

- `AuditDenial`: declared when a tool uses `AuditDenial`, with `[McpDenialRows]` naming the entity types it builds a row
  for. The host class needs nothing else for access: the models a tool names are decided by the declared models and
  gates, and a success audit by `[assembly: ApiLiteWriteAudit]`.
- `ApiLiteRefused`: written by the generator when the project declares `[assembly: ApiLiteDenialAudit]`, to hand that
  service the refusals the library decides itself ([concepts](concepts.md#refusals-the-library-decides)). A class that
  overrides it, or derives from one that does, keeps that override; a method of the same name with other parameters is
  not one.
- `Catalogue`, `OutputSchemas`, `ToolAccess`, `RequiresAuthentication` and `Dispatch`: overridden by the code the
  generator writes for the class, together with the fields `ApiLiteCatalogue`, `ApiLiteOutputSchemas` and
  `ApiLiteToolAccess`, the method `ApiLiteRegister` and, where a wrapper hands a refusal of its own to the denial audit,
  `ApiLiteWrapperRefusedAsync`. A member of the host named like one of them does not build,
  except a method overload with other parameters and an override of `Dispatch` (the codes are on the page
  [migrating to model declarations](migration-model-declaration.md#what-now-stops-a-build-that-passed)).
  The generated `Dispatch` is the overload that takes the request's `CancellationToken`; a class that overrides a
  `Dispatch` of `McpHost` (either overload) keeps it, and the generator writes none (a six-parameter one is reached
  through the default body of the other). A class with its own `Dispatch` is handed `userId` as `Guid.Empty` for a
  subject that is not a GUID, so it reads the principal's subject, `caller.UserId`, before it uses `userId`.

An application that serves its own endpoint declares a `[McpToolHost]` class that does not derive from `McpHost`
([concepts](concepts.md#serving-mcp-from-your-own-endpoint)).

`[McpTool(name)]` members, all default empty or null unless stated:

- `Description`: the tool's description; the generator emits the catalogue entry when it is set.
- `Mask`: the one literal an absent row and a denied caller share; required, and a `{argument}` placeholder echoes an
  argument. `EntryMask` and `PublishedRefusals`: the second mask, and refusals a caller may be told.
- `View` (required) and `Render` (default `Render`): the type and static method that render the OK value.
  `Structured`: a `View` method that returns a record written as the structured content. `Serialized`: the
  `JsonSerializerContext`, needed only with `ApiLiteJson=stj`.
- `StampFrom` and `Audit` (`"<entityType> <action>"`): where the row the write produced is in the OK value (`"."` when
  the OK value is that row; it needs a public `Guid` property `Id`), and the audit record of a write, filed through
  `[assembly: ApiLiteWriteAudit]`; each needs the other.
- `AuditDenial` (`"<entityType> <operation>"`), `DenialArg` (the required `Guid` argument whose value the row carries)
  and `DenialFacts` (`"<key> = <parameter>"`): the audit row of a refused caller, built by the host class's
  `AuditDenial` member.
- `Arguments` (`"<parameter> = <alias> | <alias>"`), `AliasHints`, `Required`, `RequiredGroups` and `Malformed`: the
  argument spellings, their published hints, the required arguments and groups, and the refusal literals.

`[McpAccess(class)]` states how a tool is admitted to the models it names: `Bound` (members `Model` and `Arg`, the
argument that carries the id), `Resolved` (`Model`, `Kind` and `IdArg`) or `Unscoped` (a `Reason`), plus `AbsentReason`.
It is repeatable, one for each model the tool names. A host that declares at least one model needs one on every tool; a
`Resolved` tool names a `Kind` the resolvable kinds cover and a model that declares a `Resolve` method, an `IdArg` and
an `Arg` name arguments the tool declares, and a tool that publishes every model argument optional needs an
`AbsentReason` (`APILITE022` to `APILITE028`). A host that declares no model needs none (an `Unscoped` one is accepted
and ignored, and a `Bound` or `Resolved` one names a model nobody declares: `APILITE026`).

### MCP options

The members of `ApiLiteOptions.Mcp`. Behaviour is in [concepts](concepts.md#mcp-eras-discovery-runtime-tools-and-notifications)
and [MCP events](mcp-events.md).

| Option | Default | Meaning |
| --- | --- | --- |
| `McpOptions.Eras` | `Both` | `Legacy`, `Modern` or `Both` |
| `McpOptions.AllowedOrigins` | `empty` | browser origins allowed besides the server's own |
| `McpOptions.TimeProvider` | `TimeProvider.System` | the clock of the MCP surface |
| `McpOptions.CacheTtl` | `60000 ms` | `ttlMs` of discovery and lists; zero allowed |
| `McpOptions.KeepAlive` | `15000 ms` | keep-alive comments of a stream |
| `McpOptions.MaxStreams` | `100` | open streams of the process |
| `McpOptions.StreamQueueFrames` | `64` | frames a stream may fall behind |
| `McpOptions.ProgressMinInterval` | `100 ms` | least time between progress frames |
| `McpOptions.ProgressWriteTimeout` | `10000 ms` | one blocked progress write |
| `McpOptions.Events` | `false` | the Events extension |
| `McpOptions.EventDelivery` | `Poll` | delivery modes the host offers |
| `McpOptions.EventCursorKey` | `empty` | cursor key of the in-memory source: empty or at least 32 bytes |
| `McpOptions.EventRingCapacity` | `256` | occurrences held per type |
| `McpOptions.EventPayloadMaxBytes` | `65536` | one event payload |
| `McpOptions.EventMaxEventsBound` | `1000` | greatest `maxEvents` |
| `McpOptions.EventMaxAgeMsBound` | `86400000` | greatest `maxAgeMs` |
| `McpOptions.EventArgumentsMaxBytes` | `8192` | subscription arguments |
| `McpOptions.EventArgumentsMaxDepth` | `16` | their nesting, 1 to 64 |
| `McpOptions.EventNextPollMs` | `30000` | `nextPollMs` of a poll answer |
| `McpOptions.EventStreamReadMs` | `1000` | how often a push stream reads |
| `McpOptions.EventHeartbeatMs` | `30000` | heartbeat of a stream that asks for none |
| `McpOptions.EventHeartbeatMinMs` | `1000` | least heartbeat granted |
| `McpOptions.EventHeartbeatMaxMs` | `60000` | most heartbeat granted |
| `McpOptions.WebhookTimeoutMs` | `10000` | one attempt of the default webhook client |
| `McpOptions.WebhookTtlMs` | `3600000` | grant of a subscription that asks for none |
| `McpOptions.WebhookTtlMinMs` | `60000` | least grant |
| `McpOptions.WebhookTtlMaxMs` | `86400000` | most grant that expires |
| `McpOptions.WebhookReadMs` | `1000` | how often delivery reads |
| `McpOptions.WebhookMaxAttempts` | `5` | attempts of one message |
| `McpOptions.WebhookRetryBaseMs` | `1000` | base of the exponential backoff between attempts, with jitter, capped |

## The two JSON paths

`ApiLiteJson=jsonlite` (the default) reads request bodies, writes `Outcome<T>` values and writes `[McpEnvelope]`
results through codecs the generator emits at build time with the embedded json.lite emitter, so the application
declares no JSON context. The standalone `Neemle.JsonLite` generator stands down in the same project.
`ApiLiteJson=stj` keeps the `System.Text.Json` context path of 0.1.0-pre.5 for one release so a consumer can compare
both outputs; it emits no codec, needs a `JsonSerializerContext` and an `[McpTool]` `Serialized`, and it will be
removed. Differences:

- `jsonlite`: `APILITE001` and `APILITE005` do not apply; `Serialized` is ignored; `ApiLite.JsonCodecs.g.cs` is written.
- `stj`: `APILITE001` and `APILITE005` apply; an `[McpEnvelope]` schema keeps the three default ignore names.

[JSON](json.md) states the codec roots and the value types.

## Diagnostics

Every `APILITE###` is listed in [diagnostics](diagnostics.md). `APILITE001`, `APILITE003`, `APILITE030`, `APILITE031`,
`APILITE032` and `APILITE033` are warnings and the others are errors. Configuring one:

- In the default build, `#pragma warning disable` and an `.editorconfig` severity apply to `APILITE030` and
  `APILITE031`, and `NoWarn` and `TreatWarningsAsErrors` apply.
- Under `ApiLitePreCompile=true` the runner prints `APILITE030` and the compiler's `#pragma` and `.editorconfig` do not
  reach it; `NoWarn`, `WarningsAsErrors`, `MSBuildWarningsAsErrors` and `-warnaserror` do, and plain
  `TreatWarningsAsErrors` does not. `APILITE031` comes from an analyzer that stays in the compiler, so all the
  compiler's settings apply to it.
- `APILITE032` is located by file and span: `NoWarn` reaches it and `#pragma warning disable` does not.
- Suppressing a diagnostic hides the report only; it does not make a member visible to the generators or add a
  validator.

The pre-compile runner's own errors are `PRECOMPILE000` to `PRECOMPILE006` ([pre-compile mode](precompile.md)), and the
build-property guards are `PRECOMPILE007`, `PRECOMPILE008` and `PRECOMPILE009`.

## Versioning

One property gives the build its package version: `ApiLiteVersion` in the repository's `Directory.Build.props`. The
property `Version` takes its value, so the package, the file name `Neemle.ApiLite.<version>.nupkg`, the nuspec and the
informational version of the assemblies carry the whole version. The numeric assembly version and file version are the
numeric part of it, because a pre-release label cannot be part of a four-part assembly version.

While the package is pre-release the version has the form `0.1.0-pre.N`, a SemVer pre-release label followed by an
integer (`CHANGELOG.md` has the versions); the package release notes call it pre-release with an unstable API. The three
dependencies have their own properties, which `scripts/PackCheck` compares with the packed nuspec.

The version is also written by hand in two other places, so a change of version edits all three: the `PackageReference`
of `demo/ApiLiteDemo.csproj`, which restores it from `artifacts/` only because `nuget.config` maps the package id to
that folder, and the heading of the version in `CHANGELOG.md`.

To pack another version, give the property on the command line of a pack run by hand:

```
dotnet pack src/Neemle.ApiLite/Neemle.ApiLite.csproj -c Release -o artifacts -m:1 -p:ApiLiteVersion=<version>
```

A global property wins over the assignment in `Directory.Build.props` (MSBuild's rule; this manual did not run it).
`docker/test/run.sh` takes no option, so its stages always pack the value in the file, and the demo restores the
version its own `PackageReference` names, which a pack of another version no longer provides. This manual describes
the scheme and changes no version.
