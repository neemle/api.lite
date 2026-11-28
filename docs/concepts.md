# Concepts

## What the generators read

The generators read attributes from the runtime assembly (`Neemle.ApiLite.Runtime`, namespace `Neemle.ApiLite`):

| Attribute | On | Meaning |
| --- | --- | --- |
| `[ApiController(prefix)]` | class | the class is a controller; its actions are routed under `prefix`. `Versioned` and `SkipTenantResolution` are options of the same attribute. |
| `[Get(route)]`, `[Post(route)]`, `[Put(route)]`, `[Delete(route)]` | method | the method is an action answering that verb on `route` (relative to the controller prefix). |
| `[ApiParam(description)]` | parameter or property | on an action parameter: publishes a description and, optionally, constraints (`Values`, `MinLength`, `MaxLength`, `Minimum`, `Maximum`, `Format`, ...) in OpenAPI and enforces them in the endpoint. On a property of a body record: the description of that member's MCP argument, published in `tools/list` only (the OpenAPI body schema carries none); `APILITE014` refuses one that no `[McpTool]` publishes. |
| `[Authorize]` | method | the action requires an authenticated caller (`IAuthenticator`). |
| `[RequirePermission(permission)]` | method | the action requires a permission (`IAuthorizer`) in the tenant the route resolved. |
| `[RequireTenantOwner]`, `[RequireTenantMember]`, `[RequireTenantOwnerOrPermission(permission)]` | method | replaces the default tenant access check of a route carrying the tenant token (`{tenantId}` by default) by a stricter predicate. |
| `[RequireScopeMutate]` | method | on a route carrying the scope token (`{scopeId}` by default), requires write access to the scope instead of read access. |
| `[CurrentUser]`, `[CurrentPat]` | parameter | binds the authenticated user id, or the personal access token the request came with. |
| `[McpTool(name)]` | method | the action is also an MCP tool; see the attribute's members for its description, masking and view. |
| `[McpTenancy(...)]` | method | how an MCP tool's call is admitted to a tenant or scope: `Bound` (the ids come from its arguments), `Resolved` (the host resolves an entity id to its scope) or `TenantFree` (no tenant applies). Every MCP tool declares one. |
| `[McpToolHost]` | class | the partial class the generator completes with the MCP catalogue and the typed dispatcher. |
| `[McpConfiguredMap]` | property | the property is a string-keyed map of fields defined at run time: published as one container in OpenAPI and in the MCP argument schema. See [dynamic fields](dynamic-fields.md). |

Request-body DTOs may use the legacy validation attributes of `Neemle.ApiLite.Validation` (`Required`, `Email`,
`MaxLength`, `MinLength`); the validation generator writes a validator for every type that uses them.

## What the generators write

Per assembly that references the package directly:

| File | Content |
| --- | --- |
| `ApiLite.Endpoints.g.cs` | `<Assembly>Endpoints.MapApi(app)`: one `Map<Verb>` per action, in the order authenticate, tenant check, scope check, admission stage, permission check, binding, action call, result. |
| `ApiLite.OpenApi.g.cs` | `<Assembly>OpenApi.Paths` and `<Assembly>OpenApi.Schemas`: the OpenAPI paths and component schemas as JSON fragments; `<Assembly>OpenApi.ConfiguredMaps`: the JSON pointer of every `[McpConfiguredMap]` container. |
| `ApiLite.McpTools.g.cs` | the other half of the `[McpToolHost]` class: the tool catalogue, the argument schemas and the typed dispatcher. |
| `ApiLite.Validators.g.cs` | `GeneratedValidation.Validate(...)` for the types that use the legacy validation attributes. |
| `ApiLite.Registration.g.cs` | a module initializer that registers the assembly with `ApiLiteRegistry`: its endpoint table, its OpenAPI fragments and every service its controllers need: each constructor parameter of a controller, and per action the admission stage; for an `[Authorize]` action also `IAuthenticator`, `ITenantAccess` on a route carrying the tenant or the scope token, `IAuthorizer` for a permission check and `IPermissionDenialAudit` when it audits denials (`MapApiLite()` checks them at start-up). |
| `ApiLite.McpRegistration.g.cs` | when the `[McpToolHost]` class derives from `McpHost` and has a public parameterless constructor: the overrides that hand `McpHost` the generated catalogue and dispatcher, and a module initializer that registers the host. |

The generated code lives in the namespace `Neemle.ApiLite.Generated`. The generators build it as syntax through `Neemle.CSharpComposer`;
no generator renders a text template.

## The host contract

The generated code calls a few members by name. The types that carry them are named by build properties (see
[build properties](build-properties.md)), so a host can keep its own types and point the generated code at them.

| Binding | Members the generated code calls |
| --- | --- |
| `ApiLiteApiHelpers` | `Unauthorized()`, `Forbidden()`, `ToResult<T>(Outcome<T>, Func<T?, IResult>)` |
| `ApiLiteTenantAccess` (`ITenantAccess`) | `TenantOwner(tenantId)`, `IsTenantMember(userId, tenantId)`, `HasPermission(userId, tenantId, permission)`, `CanAccessTenant(userId, tenantId)`, `CanMutateScope(userId, scopeId)`, `CanAccessScope(userId, scopeId)`, `ScopeTenantId(scopeId)` |
| `ApiLiteRequestFacts` | `Of(HttpContext)`, `TenantId`, `ScopeId` |
| `ApiLiteAdmissionStage` | `AdmitAsync(HttpContext)` |
| `[McpToolHost]` class | `Audit(...)` and `AdmitTenancy(...)` always (declared on the class or inherited from `McpHost`); `Stamp(...)` and `AuditDenial(...)` when a tool uses them |

Every binding defaults to a type the runtime ships. Authentication and authorization are registered by the host in
dependency injection: `IAuthenticator`, `IAuthorizer`, `ITenantAccess` and, when an action audits denials,
`IPermissionDenialAudit`. The library supplies no implementation of these, and `MapApiLite()` refuses to start when an
action needs one that is not registered.

## Serving: AddApiLite and MapApiLite

`AddApiLite(options)` registers `ApiLiteOptions` (OpenAPI title and version, the OpenAPI and MCP paths, the MCP server
name and instructions) and `OpenAdmissionStage` as the default `IAdmissionStage`. `MapApiLite()` then:

1. refuses to start when no generated module is registered, when more than one MCP host is, or when a service an action
   resolves is not registered (the message names each service and the actions that need it);
2. maps every registered endpoint table;
3. serves `GET /openapi.json`, assembled from every module's fragments;
4. serves `POST /mcp` when an MCP host is registered: JSON-RPC `initialize`, `ping`, `tools/list` and `tools/call`,
   with the argument checks of `McpToolIndex` before dispatch (see [below](#serving-mcp-from-your-own-endpoint)). When an `IAuthenticator` is registered every MCP call is
   authenticated with it (`401` without a caller); `McpHost.AdmitTenancy` admits `TenantFree` tools only, until the host
   class overrides it.

Module initializers run when their assembly is loaded. NativeAOT runs all of them at start-up; on the JIT runtime an
assembly that declares controllers is registered once the application has touched one of its types, so a host that
keeps controllers in a separate library references a type of it before `MapApiLite()`.

## Serving MCP from your own endpoint

`MapApiLite()` serves `POST /mcp` through `McpHost`. An application that needs its own endpoint (its own
authentication, its own checks before a tool runs, its own handling of a tool's exception) declares a
`[McpToolHost] partial class` that does not derive from `McpHost`, calls the generated `GeneratedCatalogue()`,
`GeneratedOutputSchemas()` and `GeneratedTool(...)` itself, and builds the endpoint from the runtime pieces
`McpHost` is made of:

| Piece | What it does |
| --- | --- |
| `McpJsonRpc.ServeAsync(ctx, answer, onRequestId)` | reads the body; answers `-32700` to a body that is not JSON and `-32600` to one that is not an object; reads the id with `McpRpcId.Read`; routes a notification (no id), ignores its failure and answers `202`; otherwise answers the routed text as `application/json`. `onRequestId` receives the raw id first. |
| `McpJsonRpc.Route(method, id, initialize, toolsList, toolsCall)` | answers `initialize`, `ping`, `notifications/initialized`, `tools/list` and `tools/call`, and `-32601` for any other method. |
| `McpJsonRpc.InitializeResult(name, version, instructions)` | the `initialize` result: protocol version, the tools capability, server name and version, and the optional instructions. |
| `McpToolsListJson.Render(tools, outputSchemas)` | the `tools/list` result: each tool's input schema from its argument specs (a schema node verbatim, otherwise type and hint), and its output schema when one is declared. An output schema that is not valid JSON throws. |
| `McpToolIndex(tools)` | lookup tables over the catalogue (declared names, required arguments, required groups, argument contracts, the argument vocabulary) and the checks before dispatch: `ValidateShape` (duplicates, unknown names, kinds, required, required groups, in that order) and `ValidateValues` (numbers, maps). Each returns the refusal text or null; `McpArgumentValidation.RefusedBeforeDispatch` renders it. |
| `McpMarkupLeakGate.Validate(tool, declared, arguments, isProse)` | optional: refuses a free-text argument that carries captured tool-call markup (a wrapper element, or a close tag naming a declared argument) outside a code span or fence. The host decides which arguments are free text. |

An application's own checks go between these calls; for example a policy check before `ValidateShape`, a check of its
own before `ValidateValues`, and `McpMarkupLeakGate` last, before the generated dispatcher runs the tool.

## Errors

An action returning `Outcome<T>` is answered by `ApiLiteApiHelpers.ToResult`: the helper decides the status of each
error kind and the body (`ApiHelpers` maps `NotFound` to `404`, `Forbidden` to `403`, `Conflict` to `409`, the rest
to `400`, with `{"error": "<message>"}`). An OK outcome is answered with its value and its `OkStatusCode`: `200` for
`Outcome<T>.Ok`, `201` for `Outcome<T>.Created`. Refusals the generated code writes itself (a body that is not JSON, a
declared constraint that failed) use the shape `{"error": "<message>"}`.
