# Diagnostics

The generators report these diagnostics at build time. `APILITE001` and `APILITE003` are warnings (they fail a build
that treats warnings as errors); every other one is an error. The table is taken from the generator's release-tracking
file, `src/Neemle.ApiLite.Generator/AnalyzerReleases.Unshipped.md`; the numbers follow the generator's history, and
`APILITE008` is not used.

| Id | Severity | What it reports |
| --- | --- | --- |
| `APILITE001` | Warning | With `ApiLiteJson=stj` only: a request-body DTO has no JsonSerializerContext for AOT-safe deserialization |
| `APILITE002` | Error | A route declares both the tenant route token and the scope route token, which the generated tenant-resolution hook does not support |
| `APILITE003` | Warning | An opted-in action route begins with a leading slash, which CombineRoute silently absorbs into the combined path |
| `APILITE004` | Error | An action carries [RequireScopeMutate] where the generated scope resolution hook does not run, so no gate is emitted at all |
| `APILITE005` | Error | With `ApiLiteJson=stj` only: an action returns Task<Outcome<T>> in an assembly with no JsonSerializerContext, so the generator cannot serialize T on the OK path |
| `APILITE006` | Error | An action parameter carries a Neemle.ApiLite.Validation attribute, which compiles because the attribute targets Parameter but is never read, because ValidationGenerator only iterates properties |
| `APILITE007` | Error | An [McpTool] declaration cannot be turned into an MCP wrapper |
| `APILITE009` | Error | A generated MCP wrapper binds an argument the MCP catalogue does not declare or declares with a different JSON type, drops one it declares REQUIRED, leaves a declared argument unbound so a caller's value is silently discarded, names a tool the catalogue does not carry, or the catalogue itself cannot be read |
| `APILITE010` | Error | Two [McpTool] declarations claim the same tool name, so which composition the tool reaches would depend on declaration order |
| `APILITE011` | Error | An [ApiParam] declaration sits where no generator reads it, so it would publish no description and enforce no constraint |
| `APILITE012` | Error | An [ApiParam] constraint cannot be honoured for this parameter's type, or names a format with no generated check behind it |
| `APILITE013` | Error | An envelope property states its schema constant with [McpSchemaConst] and returns a different constant, so the published schema and the serialized payload would disagree once the type is read from metadata |
| `APILITE014` | Error | A property carries [ApiParam] that no MCP tool publishes, because its declaring type is bound as a body shape by no described [McpTool] action, so the hint would compile and reach no caller |
| `APILITE015` | Error | An [McpTool] declares AuditDenial for an entity type the host declares no denial-row shape for, so a DENIED caller would reach a hook with no arm for that entity and be answered as though the request had been malformed |
| `APILITE016` | Error | A verb-carrying action declares a non-nullable [CurrentPat] parameter, which the REST pipeline has no token to bind, so the generator would hand it null against its declared type |
| `APILITE017` | Error | A property carries [McpConfiguredMap] where no configured-map container can be declared, because it is not a string-keyed map of scalars or because a second attribute states the same schema node |
| `APILITE018` | Error | An [AuditPermissionDenial] declaration is duplicated, lacks its generated permission/tenant provenance, carries blank metadata, or names anything other than one Guid route parameter |
| `APILITE019` | Error | A tenant-scoped [RequirePermission] action has neither an authenticated tenant nor scope resolution hook, so its permission check would always deny |
| `APILITE020` | Error | An action carries [RequireTenantOwner] or [RequireTenantMember] where the generated tenant resolution hook does not run, so no gate is emitted at all |
| `APILITE021` | Error | An action carries both [RequireTenantOwner] and [RequireTenantMember], which would require composing two predicates the generated hook only ever substitutes one of |
| `APILITE022` | Error | An [McpTool] declares no [McpTenancy], so no tenancy class is known for it |
| `APILITE023` | Error | An [McpTenancy] Resolved kind is not one the ApiLiteResolvableKinds type lists |
| `APILITE024` | Error | An [McpTenancy] Resolved IdArg names no argument the tool declares |
| `APILITE025` | Error | An [McpTenancy] TenantFree declares no Reason |
| `APILITE026` | Error | An [McpTenancy] declaration carries members its class does not take, or lacks ones it needs |
| `APILITE027` | Error | An [McpTenancy] TenantArg or ScopeArg names no argument the tool declares |
| `APILITE028` | Error | An [McpTool] publishes every tenant and scope argument optional and declares no AbsentReason |
| `APILITE029` | Error | The `ApiLiteJson` build property names neither `jsonlite` nor `stj` |
