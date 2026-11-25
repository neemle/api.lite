# Concepts

## What the generators read

The generators read attributes from the runtime assembly (`Neemle.Api.Lite.Runtime`, namespace `Neemle.Api.Lite`):

| Attribute | On | Meaning |
| --- | --- | --- |
| `[ApiController(prefix)]` | class | the class is a controller; its actions are routed under `prefix`. `Versioned` and `SkipTenantResolution` are options of the same attribute. |
| `[Get(route)]`, `[Post(route)]`, `[Put(route)]`, `[Delete(route)]` | method | the method is an action answering that verb on `route` (relative to the controller prefix). |
| `[ApiParam(description)]` | parameter or property | publishes a description and, optionally, constraints (`Values`, `MinLength`, `MaxLength`, `Minimum`, `Maximum`, `Format`, ...) in OpenAPI and enforces them in the endpoint. |
| `[Authorize]` | method | the action requires an authenticated caller (`IAuthenticator`). |
| `[RequirePermission(permission)]` | method | the action requires a permission (`IAuthorizer`) in the tenant the route resolved. |
| `[RequireTenantOwner]`, `[RequireTenantMember]`, `[RequireTenantOwnerOrPermission(permission)]` | method | replaces the default tenant access check of a `{workspaceId}` route by a stricter predicate. |
| `[RequireProjectMutate]` | method | on a `{projectId}` route, requires write access to the project instead of read access. |
| `[CurrentUser]`, `[CurrentPat]` | parameter | binds the authenticated user id, or the personal access token the request came with. |
| `[McpTool(name)]` | method | the action is also an MCP tool; see the attribute's members for its description, masking and view. |
| `[McpAccountScope(...)]` | method | how an MCP tool's call is scoped to an account: `Bound`, `Resolved` or `AccountFree`. Every MCP tool declares one. |
| `[McpToolHost]` | class | the partial class the generator completes with the MCP catalogue and the typed dispatcher. |

Request-body DTOs may use the legacy validation attributes of `Neemle.Api.Lite.Validation` (`Required`, `Email`,
`MaxLength`, `MinLength`); the validation generator writes a validator for every type that uses them.

## What the generators write

Per assembly that references the package directly:

| File | Content |
| --- | --- |
| `ApiLite.Endpoints.g.cs` | `<Assembly>Endpoints.MapApi(app)`: one `Map<Verb>` per action, in the order authenticate, tenant check, project check, admission stage, permission check, binding, action call, result. |
| `ApiLite.OpenApi.g.cs` | `<Assembly>OpenApi.Paths` and `<Assembly>OpenApi.Schemas`: the OpenAPI paths and component schemas as JSON fragments. |
| `ApiLite.McpTools.g.cs` | the other half of the `[McpToolHost]` class: the tool catalogue, the argument schemas and the typed dispatcher. |
| `ApiLite.Validators.g.cs` | `GeneratedValidation.Validate(...)` for the types that use the legacy validation attributes. |

The generated code lives in the namespace `Neemle.Api.Lite.Generated`.

## The host contract

The generated code calls a few members by name. The types that carry them are named by build properties (see
[build properties](build-properties.md)), so a host can keep its own types and point the generated code at them.

| Binding | Members the generated code calls |
| --- | --- |
| `ApiLiteApiHelpers` | `Unauthorized()`, `Forbidden()`, `ToResult<T>(Outcome<T>, Func<T?, IResult>)` |
| `ApiLiteTenantAccess` (`ITenantAccess`) | `TenantOwner(tenantId)`, `IsTenantMember(userId, tenantId)`, `HasPermission(userId, tenantId, permission)`, `CanAccessTenant(userId, tenantId)`, `CanMutateProject(userId, projectId)`, `CanAccessProject(userId, projectId)`, `ProjectTenantId(projectId)` |
| `ApiLiteRequestFacts` | `Of(HttpContext)`, `TenantId`, `ProjectId` |
| `ApiLiteAccountStage` | `AdmitAsync(HttpContext)` |
| `[McpToolHost]` class | `Audit(...)` and `AdmitAccount(...)` always; `Stamp(...)` and `AuditDenial(...)` when a tool uses them |

Authentication and authorization are registered by the host in dependency injection: `IAuthenticator`, `IAuthorizer`
and, when an action audits denials, `IPermissionDenialAudit`. The library supplies no implementation of these.

## Errors

An action returning `Outcome<T>` is answered by `ApiLiteApiHelpers.ToResult`: the helper decides the status of each
error kind and the body (the demo's helper maps `NotFound` to `404`, `Forbidden` to `403`, `Conflict` to `409`, the rest
to `400`, with `{"error": "<message>"}`). Refusals the generated code writes itself (a body that is not JSON, a
declared constraint that failed) use the shape `{"error": "<message>"}`.
