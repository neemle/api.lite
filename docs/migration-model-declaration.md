# Migrating to compile-time model declarations

This is the one page that uses the words tenant and workspace, for the surface being left. Everywhere else the library
speaks of a **model**: a kind of resource that your application owns, named by a route token (`{orgId}`) or by the
`[McpAccess]` of an MCP tool, that has an id type and the questions your code answers about it.

Before this change the library knew the tenant and its scope inside it: the attributes `[RequireTenantOwner]`,
`[RequireTenantMember]`, `[RequireTenantOwnerOrPermission]`, `[RequireScopeMutate]` and `[McpTenancy]`, the
`ITenantAccess` service, the `RequestFacts` and `PermissionDenialAudit` types, the route tokens `{tenantId}` and
`{scopeId}` and a three-argument `IAuthorizer`. None of that is in the library now. The library has no idea what a
tenant is: your application declares the models it has with assembly attributes, the generators read the declarations at
build time, and the generated code calls the methods of your own types. A host with no models needs to declare nothing,
and no route or tool of it is gated by a model.

The declaration surface is a clean break: there are no aliases, no `[Obsolete]` spellings and no compatibility package.
The surface is on the main branch of the source, and no package carries it yet: a release, a version number and a
changelog entry are a separate decision of their own, so do not read this page against a package you already have.

## What you do, in order

1. **Move the access service into your application.** The library no longer ships `ITenantAccess`. Keep the methods you
   have, in a class of your own, and change their shape only where the table below says so. Register the class in
   dependency injection as before; `MapApiLite()` names it at start-up when it is missing.
2. **Declare the models** with `[assembly: ApiLiteModel(token, idType, typeof(Service), ...)]`, one for each route token
   you used: the tenant becomes a root model, the scope a model whose `Parent` is the tenant model. `Reach` names the
   method that answers whether the caller may reach an id, `ParentOf` the method that finds the parent's id,
   `Permission` the method that answers a permission question about the root, `Resolve` the method that turns an entity
   id of a named kind into the model's id.
3. **Declare the gates.** Each of your old role attributes (`[RequireTenantOwner]` and the others) becomes a class of
   your own and one `[assembly: ApiLiteGate(typeof(Attribute), Model = "...", Method = nameof(Service.Method))]`. A gate
   attribute with one string constructor argument has a method that takes that string as its third parameter. Copy the
   old classes into your application; the library does not read an attribute that no `ApiLiteGate` declares, so a role
   attribute with no declaration gates nothing.
4. **Replace `[McpTenancy]` by `[McpAccess]`.** `Bound(TenantArg, ScopeArg)` becomes one
   `[McpAccess(McpAccessClass.Bound, Model = ..., Arg = ...)]` for each model argument, `Resolved` stays `Resolved` with
   the model that resolves it, and `TenantFree` becomes `[McpAccess(McpAccessClass.Unscoped, Reason = ...)]` on a host
   that declares models. A host that declares no model needs no access declaration on any tool (an `Unscoped` one is
   accepted and ignored, and a `Bound` or `Resolved` one names a model nobody declares: `APILITE026`): delete the line.
5. **Rename `SkipTenantResolution` to `SkipResourceGates`.** It is the same switch under a neutral name, there is no
   alias, and it turns the model gates off for the controller on REST; on MCP it removes the default question, and a
   gate the tool declares is still asked.
6. **Replace an `AdmitTenancy` override** by the model's `Resolve` and `Reach` methods. `McpHost.AdmitTenancy` is gone:
   a refusal is the tool error of kind `Forbidden` with the text `Forbidden`, the same body REST answers with `403`; the
   text an override used to choose is no longer yours to choose.
7. **Replace `RequestFacts` and `PermissionDenialAudit`** by your own types and declare them with
   `[assembly: ApiLiteFacts(typeof(YourFacts))]` and
   `[assembly: ApiLiteDenialAudit(typeof(Service), nameof(Service.Method))]`. The success audit of a write (`StampFrom`
   with `Audit`) is declared with `[assembly: ApiLiteWriteAudit(typeof(Service), nameof(Service.Method))]`; the `Audit`
   member of `McpHost` is gone and the `Stamp` member your host class declared is no longer called.
8. **Make `IAuthorizer` two-argument.** It is `HasPermissionAsync(string userId, string permission)` and nothing else. A
   check that needed the tenant moves to the `Permission` method of the root model, which receives the id.
9. **Take the removed build properties out of the project.** They have no effect now; see [what to read before you
   upgrade](#what-to-read-before-you-upgrade).

## Old symbol, new declaration

| Old | New |
| --- | --- |
| `ITenantAccess`, the `ApiLiteTenantAccess` binding | your own service class, named by `typeof(Service)` of each `[assembly: ApiLiteModel]` |
| `CanAccessTenant(userId, tenantId)`, `CanAccessScope(userId, scopeId)` | `Reach`: `Task<bool> Method(Guid caller, TId id)` of the model |
| `ScopeTenantId(scopeId)` | `ParentOf`: `Task<TParentId?> Method(TId id)`, with `Parent = "<token>"`; a parent that is not found refuses the call |
| `HasPermission(userId, tenantId, permission)`, the third argument of `IAuthorizer` | `Permission`: `Task<bool> Method(Guid caller, TRootId id, string permission)` of the root model |
| `TenantOwner`, `IsTenantMember`, `CanMutateScope` | a gate method `Task<bool> Method(Guid caller, TId id)` of a model |
| `[RequireTenantOwner]`, `[RequireTenantMember]`, `[RequireScopeMutate]` | your own attribute class and `[assembly: ApiLiteGate(typeof(It), Model = "...", Method = "...")]` |
| `[RequireTenantOwnerOrPermission(permission)]` | your own attribute class with one string argument; its gate method is `Task<bool> Method(Guid caller, TId id, string argument)` |
| `[McpTenancy(Bound, TenantArg = "a", ScopeArg = "b")]` | `[McpAccess(McpAccessClass.Bound, Model = "...", Arg = "a")]` and one for `b` |
| `[McpTenancy(Resolved, Kind = k, IdArg = a)]` | `[McpAccess(McpAccessClass.Resolved, Model = "...", Kind = k, IdArg = a)]`; the model needs a `Resolve` method, `Task<TId?> Method(string kind, string idValue)` |
| `[McpTenancy(TenantFree, Reason = r)]` | `[McpAccess(McpAccessClass.Unscoped, Reason = r)]` on a host with models; nothing on a host with none |
| `AbsentReason` of `[McpTenancy]` | `AbsentReason` of `[McpAccess]`, with the same meaning |
| `ApiController.SkipTenantResolution` | `ApiController.SkipResourceGates` |
| `McpHost.AdmitTenancy` | `Reach`, `Resolve` and the gates of the models the tool names; the refusal is the standard `Forbidden` |
| `RequestFacts`, `ApiLiteRequestFacts` | your own facts type with a static `Of(HttpContext)` that returns it, and one settable member for each model, named after the token with its first letter in upper case and typed as the id type made nullable, declared with `[assembly: ApiLiteFacts]` |
| `PermissionDenialAudit`, `IPermissionDenialAudit` | your own service, declared with `[assembly: ApiLiteDenialAudit]`; its method takes `actor`, `entityType`, `entityId`, `attempted` and the model tokens it wants, bound by parameter name |
| `McpHost.Audit` | `[assembly: ApiLiteWriteAudit]`: its method takes `actor`, `entityType`, `entityId`, `action` and model tokens, bound by name; a model token is read from the member of the row `StampFrom` names that is called after it |
| `Stamp` of your host class | nothing: the generated code no longer calls it, and `StampFrom` names the row the audit is about |
| `McpPermission`, `McpPermissionAnswer` | nothing: the generated code calls the `Permission` method of your model, or `IAuthorizer`, directly |
| `[McpTool(DenialTenant = ...)]` | `DenialArg`, the required `Guid` argument whose value the row of `AuditDenial` carries |
| `IAuthorizer.HasPermissionAsync(userId, permission, tenantId)` | `HasPermissionAsync(userId, permission)` and the `Permission` method of the root model |

## Removed

Types and members of `Neemle.ApiLite.Runtime`, removed without a replacement of the same name (the `Stamp` your host
class declared is no longer called either): `ITenantAccess`, `RequireTenantOwnerAttribute`,
`RequireTenantMemberAttribute`, `RequireTenantOwnerOrPermissionAttribute`, `RequireScopeMutateAttribute`,
`McpTenancyAttribute` and `McpTenancyClass`, `McpHost.AdmitTenancy`, `McpHost.Audit`, `McpPermission`,
`McpPermissionAnswer`, `RequestFacts`, `PermissionDenialAudit`, `IPermissionDenialAudit`,
`ApiControllerAttribute.SkipTenantResolution`, `McpToolAttribute.DenialTenant` and the three-argument form of
`IAuthorizer`. The integration tests of isolation between models are the class `SecTenantIsolationTests`
(`tests/Neemle.ApiLite.IntegrationTests/SecTenantIsolationTests.cs`), whose name keeps the old word.

Build properties, removed: `ApiLiteTenantAccess`, `ApiLiteRequestFacts`, `ApiLiteTenantRouteToken` and
`ApiLiteScopeRouteToken`. The route tokens are the tokens of your declared models now, and a `StampFrom` value no longer
carries a tenant or scope id. The keys `ApiLiteTenantAccess` and the other three are no longer given to the compiler or
to the pre-compile runner.

## What to read before you upgrade

These are the places where a host that changed nothing still builds and the behaviour is different, and the limits of
what the build reports. Read this list before you upgrade.

- **A route token that no model declares is not gated.** A host that set `ApiLiteTenantAccess` to its own type and used
  none of the removed types builds without a diagnostic, and its `{tenantId}` routes are no longer asked about the
  tenant: the property is ignored and an undeclared token is just a route parameter. The same holds for `{scopeId}`. A
  permission on such a route is asked with the user only. Declare the model before you upgrade.
- **A role attribute of your own that no `ApiLiteGate` declares is no gate.** It compiles and is not read.
- **A facts type named by the removed `ApiLiteRequestFacts` property is no longer stamped.** Declare
  `[assembly: ApiLiteFacts]`.
- **The three-argument `HasPermissionAsync` is never called.** A class, record or struct that implements `IAuthorizer`
  and also has a public instance `Task<bool> HasPermissionAsync(string, string, Guid?)` with no `ref`, `out` or `in`
  parameter and no type parameter, declared or inherited from a base class, is `APILITE062`. A differently shaped
  overload (another return type such as `ValueTask<bool>`, another parameter list, a static or generic method) is not
  reported, and is not called either. A check that lived in that method is not asked any more, so the build refuses the
  class instead of letting it open. The remedy: move the check into the two-argument method, or into a `Permission`
  method of a model, which receives the id (the two-argument method receives none), then remove or rename the old
  method. For an inherited method fix the library, or implement `IAuthorizer` on a class that does not inherit it. The
  refusal cannot be suppressed with `#pragma`, and `NoWarn` silences it for the whole project, every authorizer
  included. It is not reported for an authorizer in an assembly that is not referenced at compile time, with the
  package's analyzers off, or with the diagnostic suppressed.
- **Declarations are read for the compilation that generates the call.** A controller of a referenced project that has
  no `[assembly: ApiLiteModel]` of its own gets no model gate from the project that references it. A gate or a model
  that any referenced assembly declares counts: a project that serves a method with such a gate declares the gate too
  (`APILITE063`), and one that names such a model in a route or a tool declares the model too (`APILITE064`); for
  `APILITE064` only, it may instead set `SkipResourceGates` on the REST controller or mark the tool `Unscoped` with a
  `Reason`.
- **`[assembly: ApiLiteWriteAudit]`, `[assembly: ApiLiteDenialAudit]` and `[assembly: ApiLiteFacts]` are per assembly.**
  One in a referenced assembly does not apply to the calls this project generates. The build reports a missing audit
  declaration when an action or tool of this project needs it (`APILITE007`, `APILITE018`, `APILITE034`); a missing
  facts declaration is not reported, and the stage is shown no facts.
- **`StampFrom` without `Audit` is an error, and `Audit` needs `[assembly: ApiLiteWriteAudit]`.** The `Stamp` member
  your host class declared is not called.
- **A tool of a `SkipResourceGates` controller has no default question and stamps no facts**, but a gate it declares is
  still asked, and stamps the facts. The admission stage is shown only the arguments of the gated model: an argument
  with no gate is not shown to it, even when a permission is asked about it.
- **A gate attribute is read from a method only.** A gate on a type, or on a tool that authenticates nobody, is
  `APILITE063`.
- **Questions run in a fixed order.** On a tool, every `Resolve` runs first, then every id is read, and only then are
  the models asked, in the order of the tool's `[McpAccess]` attributes as they are written, so a tool whose first
  `[McpAccess]` names the tenant argument and a later one a scope under another tenant asks the tenant argument first.
  The parent of a scope is asked for right after the scope's own `Reach`, for each scope, and a scope whose parent is
  not found is refused.
- **A route is asked about one model.** A second declared model on a route is renamed (the URL does not change) and
  checked in the action; a referenced route of this shape is fixed in its library, or the reference is removed
  (`APILITE002`, `APILITE064`).

### What now stops a build that passed

- A public `override` of an `[Authorize]` method is `APILITE063`. To serve it public on purpose declare it with `new`;
  behind an abstract method or an interface remove `[Authorize]` from that declaration. The same advice holds for a gate
  or permission behind an overridable base method. A served method declared `new` below an overridable base method with
  the same parameter types is not refused for the gate or `[Authorize]` of the base; an overload, or a `new` method of
  an unrelated class, hides nothing and the base stays refused.
- A gate or `[Authorize]` on a base declaration is not a way to publish a contract to hosts: a library's unserved
  virtual, abstract or interface method that carries one is `APILITE063` in the library's own build. Put it on the
  served method. A gate or permission behind a served method is answered by the served method's own gate or
  `[RequirePermission]` respectively; one kind does not answer the other.
- `[Authorize]` on a type that a request binds (a body record, its base or member types, a tool argument type) is
  `APILITE063` when a call that binds it authenticates nobody, and a DTO or model library that runs the generator and
  writes `[Authorize]` on a record or class that is not abstract and that none of its own calls binds or reads fails its
  own build the same way: remove the attribute, it changes nothing. `[Authorize]` on a method that is not served (a
  mapped lambda, a hand-mapped method, a local function, a record controller method) is `APILITE063`, and `[Authorize]`
  on a class covers only the actions and tools that class declares: a class that is not abstract, declares none and is
  not read through a deriving class that declares one (a deriving class that declares none, or a static handler class)
  is `APILITE063`, while an abstract class, and a class read through a deriving class that declares an action, are not
  reported.
- `[CurrentUser]` or `[CurrentPat]` on a parameter of anything but a served method, `[CurrentPat]` on a parameter that
  also carries `[CurrentUser]` (on a REST action the first always won, on a tool both together were already an error;
  remove one) and a `Bound` or `Resolved` `[McpAccess]` on a method that is no tool are `APILITE063`.
- A referenced served type is read through its constructors with their parameters, and through the accessors and
  constructors of a body type a served call binds: `[CurrentUser]`, `[CurrentPat]` or a declared gate on such a
  parameter is `APILITE063` naming the owner and its assembly, and the remedy is in that assembly.
- A `[McpToolHost]` class that derives from `McpHost` gets these members in `ApiLite.McpRegistration.g.cs`: the private
  static readonly fields `ApiLiteCatalogue`, `ApiLiteOutputSchemas` and `ApiLiteToolAccess`, the internal static method
  `ApiLiteRegister`, and the protected overrides `Catalogue`, `OutputSchemas`, `ToolAccess`, `RequiresAuthentication`
  and `Dispatch` (the last only when the class does not override a `Dispatch` of `McpHost`, either overload). A member
  of your own named like a generated field or property is `CS0102`, whatever its kind; a property or field named like a
  generated method is `CS0102`, and a method with the same signature is `CS0111`; a method overload with other
  parameters, such as `ApiLiteRegister(int)` or `Dispatch(int)`, builds. `ToolAccess` and `ApiLiteToolAccess` are the
  two the declarations added: your own property `ToolAccess` is `CS0102` and `CS0114` (it hides the inherited
  `McpHost.ToolAccess`), your own field `ApiLiteToolAccess` is `CS0102`, and a hand-written class that derives from
  `McpHost` and declares a member `ToolAccess` is `CS0114`, a warning by default and an error under
  `TreatWarningsAsErrors`. Rename your member.
- A source generator that fails (`CS8785`) fails the build. `ApiLiteAllowGeneratorFailure=true` turns that off.
- A tool argument type nested more than 64 levels, or with more than 50000 member paths, is read no further for
  `APILITE064`, and a recursive generic type as a tool argument is `APILITE007`.

### A declaration the host does not read in a reference

A reference is read only through what a served call passes through: the tool or action method with its parameters and
return value, the methods behind and below it, the attributes of its types, the constructors of the type that contains
it with their parameters, the attributes, constructors, properties and accessors of a bound body type, and the assembly
and module attributes of those assemblies. A gate, a derived gate, `[RequirePermission]` or `[Authorize]` written on an
unserved method of a reference, and accessors, fields, events and enums outside that set, are not read, and nothing
reports them. Fix the library: the host cannot change it.

## Worked example: a host shaped like a tenant and its scopes

The first model is the tenant, the second a scope inside it. The declarations below are quoted from
`tests/Neemle.ApiLite.TestSupport/ModelRestHosts.cs`, which the test projects compile and run; its `LeaseVibeTypes`
holds the service `LvAccess`, the four gate attribute classes, the facts type and the audit service they name.

The five assembly declarations (`ApiLiteModel`, `ApiLiteGate`, `ApiLiteFacts`, `ApiLiteDenialAudit` and
`ApiLiteWriteAudit`) are in the namespace `Neemle.ApiLite.Declarations`, and the thirteen validation attributes
(`Required`, `Email`, `Url`, `MinLength`, `MaxLength`, `Minimum`, `Maximum`, `MinItems`, `MaxItems`, `OneOf`, `Pattern`,
`Check` and `Valid`) are in `Neemle.ApiLite.Validation`; `McpAccess`, `McpAccessClass` and the other attributes of the
library are in `Neemle.ApiLite`. The package adds no implicit using, so each block that needs one shows it, and a
block is compiled as a file of its own with the usings it shows and the implicit usings of the web SDK.

<!-- quoted: tests/Neemle.ApiLite.TestSupport/ModelRestHosts.cs -->
```csharp
using System;
using Neemle.ApiLite.Declarations;

[assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(LvAccess), Reach = nameof(LvAccess.CanAccessTenant),
    Permission = nameof(LvAccess.TenantPermission))]
[assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(LvAccess), Reach = nameof(LvAccess.CanAccessScope),
    Parent = "tenantId", ParentOf = nameof(LvAccess.ScopeTenantId))]
```

<!-- quoted: tests/Neemle.ApiLite.TestSupport/ModelRestHosts.cs -->
```csharp
using Neemle.ApiLite.Declarations;

[assembly: ApiLiteGate(typeof(LvOwnerAttribute), Model = "tenantId", Method = nameof(LvAccess.TenantOwner))]
[assembly: ApiLiteGate(typeof(LvMemberAttribute), Model = "tenantId", Method = nameof(LvAccess.IsTenantMember))]
[assembly: ApiLiteGate(typeof(LvKeyedAttribute), Model = "tenantId", Method = nameof(LvAccess.TenantKeyed))]
[assembly: ApiLiteGate(typeof(LvMutateAttribute), Model = "scopeId", Method = nameof(LvAccess.CanMutateScope))]
```

<!-- quoted: tests/Neemle.ApiLite.TestSupport/ModelRestHosts.cs -->
```csharp
using Neemle.ApiLite.Declarations;

[assembly: ApiLiteFacts(typeof(LvFacts))]
[assembly: ApiLiteDenialAudit(typeof(LvAudit), nameof(LvAudit.Record))]
```

The facts type is the one part of the host that holds state; it is a plain class with a static `Of`, and the generated
code writes the ids it has asked about into it before the admission stage runs:

<!-- quoted: tests/Neemle.ApiLite.TestSupport/ModelRestHosts.cs -->
```csharp
using System;
using Microsoft.AspNetCore.Http;

public sealed class LvFacts
{
    private static readonly object Key = new();

    public Guid? TenantId { get; set; }
    public Guid? ScopeId { get; set; }

    public static LvFacts Of(HttpContext ctx)
    {
        if (ctx.Items.TryGetValue(Key, out var stored) && stored is LvFacts facts) return facts;
        var created = new LvFacts();
        ctx.Items[Key] = created;
        return created;
    }
}
```

The actions that name the tokens, quoted from `tests/Neemle.ApiLite.UnitTests/ModelRest/ModelEndpointGoldenTests.cs`;
they are members of a class marked `[ApiController]`, in a file with `using Neemle.ApiLite;` and
`using Microsoft.AspNetCore.Http;`:

<!-- quoted: tests/Neemle.ApiLite.UnitTests/ModelRest/ModelEndpointGoldenTests.cs -->
```csharp
[Authorize] [RequirePermission("p.read")] [AuditPermissionDenial("e", "a")] [Get("t/{tenantId}")]
public Task<IResult> T(Guid tenantId) => null!;
[Authorize] [LvKeyed("billing")] [Get("k/{tenantId}")] public Task<IResult> K(Guid tenantId) => null!;
[Authorize] [RequirePermission("p.read")] [Get("s/{scopeId}")] public Task<IResult> S(Guid scopeId) => null!;
```

An action that names the tenant token is asked `CanAccessTenant`, or the gate method when it carries a gate attribute;
one that names the scope token is asked `CanAccessScope`, then `ScopeTenantId` for the parent, and the facts carry both
ids. A `[RequirePermission]` on such an action is asked of `TenantPermission` with the id of the root, the tenant, and a
denial that carries `[AuditPermissionDenial]` is filed with `LvAudit.Record`, which receives the tenant id because it
names the `tenantId` token as a parameter. Replacing the old `IAuthorizer` third argument is exactly that: the
permission question moved from a parameter of the authorizer to a method of the model that owns the id.

## Worked example: a second host with an organisation, a project and a job

The same declarations with other names and other id types: the root is a string, the child an `int`, and the grandchild
a `long`. Nothing in the library knows which of them is a tenant. The declarations are quoted from the same file
(`SecondModels` and `SecondTypes`), and `tests/Neemle.ApiLite.IntegrationTests/ModelRest/ModelSecondHostRuntimeTests.cs`
runs them over REST.

<!-- quoted: tests/Neemle.ApiLite.TestSupport/ModelRestHosts.cs -->
```csharp
using System;
using Neemle.ApiLite.Declarations;

[assembly: ApiLiteModel("orgId", typeof(string), typeof(OrgAccess), Reach = nameof(OrgAccess.OrgReach),
    Permission = nameof(OrgAccess.OrgPermission))]
[assembly: ApiLiteModel("projectId", typeof(int), typeof(OrgAccess), Reach = nameof(OrgAccess.ProjectReach),
    Parent = "orgId", ParentOf = nameof(OrgAccess.OrgOfProject))]
[assembly: ApiLiteModel("jobId", typeof(long), typeof(OrgAccess), Reach = nameof(OrgAccess.JobReach),
    Parent = "projectId", ParentOf = nameof(OrgAccess.ProjectOfJob))]
[assembly: ApiLiteGate(typeof(ProjectEditAttribute), Model = "projectId", Method = nameof(OrgAccess.ProjectEdit))]
[assembly: ApiLiteFacts(typeof(OrgFacts))]
[assembly: ApiLiteDenialAudit(typeof(OrgAudit), nameof(OrgAudit.Record))]
```

<!-- quoted: tests/Neemle.ApiLite.TestSupport/ModelRestHosts.cs -->
```csharp
using System;
using Microsoft.AspNetCore.Http;

public sealed class OrgFacts
{
    private static readonly object Key = new();

    public string? OrgId { get; set; }
    public int? ProjectId { get; set; }
    public long? JobId { get; set; }

    public static OrgFacts Of(HttpContext ctx)
    {
        if (ctx.Items.TryGetValue(Key, out var stored) && stored is OrgFacts facts) return facts;
        var created = new OrgFacts();
        ctx.Items[Key] = created;
        return created;
    }
}
```

The actions of that host, quoted from the integration test, show how a route names its model. They are members of a
class marked `[ApiController]`, in a file with `using Neemle.ApiLite;` and `using Microsoft.AspNetCore.Http;`, and the
first member is the helper the actions share, which answers with the ids the facts hold:

<!-- quoted: tests/Neemle.ApiLite.IntegrationTests/ModelRest/ModelSecondHostRuntimeTests.cs -->
```csharp
private static Task<IResult> Seen(HttpContext ctx) => Task.FromResult(Results.Text(
    "ran:" + OrgFacts.Of(ctx).OrgId + ":" + OrgFacts.Of(ctx).ProjectId + ":" + OrgFacts.Of(ctx).JobId,
    "text/plain"));
[Authorize] [Get("o/{orgId}")] public Task<IResult> Org(string orgId, HttpContext ctx) => Seen(ctx);
[Authorize] [Get("p/{projectId}")] public Task<IResult> Project(int projectId, HttpContext ctx) => Seen(ctx);
[Authorize] [Get("j/{jobId}")] public Task<IResult> Job(long jobId, HttpContext ctx) => Seen(ctx);
[Authorize] [ProjectEdit] [Get("e/{projectId}")]
public Task<IResult> Edit(int projectId, HttpContext ctx) => Seen(ctx);
[Authorize] [RequirePermission("p.read")] [AuditPermissionDenial("entity", "read")] [Get("jp/{jobId}")]
public Task<IResult> JobPermission(long jobId, HttpContext ctx) => Seen(ctx);
```

A call to `p/7` is asked `ProjectReach(7)` and then `OrgOfProject(7)`, and the facts carry the project and its
organisation. A `[RequirePermission]` on `jp/{jobId}` is asked of `OrgPermission` with the organisation at the root of
the chain.

## Messages and ids

The ids of the diagnostics the old surface used are kept (`APILITE002`, `APILITE004`, `APILITE018` to `APILITE028`,
`APILITE034`, `APILITE035`, `APILITE040`) with neutral text; they are all unreleased, so nothing shipped changes
meaning. The declarations have their own ids, `APILITE054` to `APILITE065`. All of them are on the [diagnostics
page](diagnostics.md).

A host whose own wording matters changes in one place: an old `403` or tool error text that an `AdmitTenancy` override
chose is the standard `Forbidden` now.
