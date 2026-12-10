; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
APILITE001 | ApiLite | Warning | With ApiLiteJson=stj only: a request-body DTO has no JsonSerializerContext for AOT-safe deserialization
APILITE002 | ApiLite | Error | A route names more than one declared model route token, which the generated model gate hook does not support (one declared token per route); a controller that skips resource gates runs no model gate, so it is never reported for it
APILITE003 | ApiLite | Warning | An action route begins with a leading slash on a controller that uses a route prefix (an [ApiController] prefix or Versioned = true), where the slash is dropped when the route is joined to the prefix, so the route is not the absolute path it appears to be
APILITE004 | ApiLite | Error | An action carries the gate attribute of a model that has a parent where the generated model gate does not run, so no gate is emitted at all
APILITE005 | ApiLite | Error | With ApiLiteJson=stj only: an action returns Task<Outcome<T>> in an assembly with no JsonSerializerContext, so the generator cannot serialize T on the OK path
APILITE006 | ApiLite | Error | An action parameter carries a Neemle.ApiLite.Validation attribute ([Required], [MinLength], [MaxLength] or [Email]), which compiles on a parameter but is read by nothing there; put it on a property of a request body type the generated validator covers (see concepts.md, Which body types are validated; the validator reads [Required] on a string, Guid, DateTime, DateTimeOffset or numeric property or a nullable of one of those, and the other three on a string), or validate in the action
APILITE007 | ApiLite | Error | An [McpTool] declaration cannot be turned into an MCP wrapper
APILITE009 | ApiLite | Error | A generated MCP wrapper binds an argument the MCP catalogue does not declare or declares with a different JSON type, drops one it declares REQUIRED, leaves a declared argument unbound so a caller's value is silently discarded, names a tool the catalogue does not carry, or the catalogue itself cannot be read
APILITE010 | ApiLite | Error | Two [McpTool] declarations claim the same tool name, so which composition the tool reaches would depend on declaration order
APILITE011 | ApiLite | Error | An [ApiParam] declaration sits where no generator reads it, so it would publish no description and enforce no constraint
APILITE012 | ApiLite | Error | An [ApiParam] constraint cannot be honoured for this parameter's type, or names a format with no generated check behind it
APILITE013 | ApiLite | Error | An envelope property states its schema constant with [McpSchemaConst] and returns a different constant, so the published schema and the serialized payload would disagree once the type is read from metadata
APILITE014 | ApiLite | Error | A property carries [ApiParam] that no MCP tool publishes, because its declaring type is bound as a body shape by no described [McpTool] action, so the hint would compile and reach no caller
APILITE015 | ApiLite | Error | An [McpTool] declares AuditDenial for an entity type the host declares no denial-row shape for, so a DENIED caller would reach a hook with no arm for that entity and be answered as though the request had been malformed
APILITE016 | ApiLite | Error | A verb-carrying action declares a non-nullable [CurrentPat] parameter, which the REST pipeline has no token to bind, so the generator would hand it null against its declared type
APILITE017 | ApiLite | Error | A property carries [McpConfiguredMap] where no configured-map container can be declared, because it is not a string-keyed map of scalars or because a second attribute states the same schema node
APILITE018 | ApiLite | Error | An [AuditPermissionDenial] declaration is not emitted because the action declares it more than once, has no [RequirePermission] or no declared model route token of a model that has no parent on an authenticated action, gives a blank entity type or attempted text, or names an EntityIdRouteParameter that is not exactly one Guid route parameter
APILITE019 | ApiLite | Error | A [RequirePermission] action that needs a model id has no authenticated model gate running for it, so its permission check would always deny; a permission listed in the assembly metadata Neemle.ApiLite.ModelFreePermissions.v1 needs no model id and is exempt
APILITE020 | ApiLite | Error | An action carries the gate attribute of a model that has no parent where the generated model gate does not run, so no gate is emitted at all
APILITE021 | ApiLite | Error | An action, or an [McpTool], carries more than one gate attribute, which would require composing questions the generated gate only ever substitutes one of
APILITE022 | ApiLite | Error | An [McpTool] carries no access declaration in a host that declares at least one model (no [McpAccess]) or that writes [McpTenancy] on another tool, so no access class is known for it; a host that declares no model needs none
APILITE023 | ApiLite | Error | A Resolved [McpAccess] names a kind the resolvable kinds do not cover
APILITE024 | ApiLite | Error | A Resolved [McpAccess] IdArg names no argument the tool declares
APILITE025 | ApiLite | Error | An Unscoped [McpAccess] declares no Reason
APILITE026 | ApiLite | Error | An [McpAccess] declaration carries members its class does not take, lacks ones it needs, or names a model that is not declared or has no Resolve method
APILITE027 | ApiLite | Error | A Bound [McpAccess] Arg names no argument the tool declares
APILITE028 | ApiLite | Error | An [McpTool] publishes every model argument optional and declares no AbsentReason
APILITE029 | ApiLite | Error | The ApiLiteJson build property names neither jsonlite nor stj
APILITE031 | ApiLite | Warning | A public property of a type the ApiLite generators read is one they never saw, because another generator added it after they read the type, so the generated JSON codec, OpenAPI and MCP schemas and validators leave it out
APILITE032 | ApiLite | Warning | A validation rule is on a property the generated validator cannot read (static, an indexer, no getter, or a getter that is not public or internal), so the rule is not checked and the property's value is accepted unchecked
APILITE030 | ApiLite | Warning | A request body's type has Neemle.ApiLite.Validation rules but gets no generated validator (declared in a referenced assembly, generic, or nested in a generic type), so the endpoint accepts it unchecked
APILITE033 | ApiLite | Warning | A validation rule is on a member an MCP tool never sets (the tool binds the positional members of a body shape and no other), so the tool does not call the type's validator and none of the rules of that shape is checked
APILITE034 | ApiLite | Error | An [AuditPermissionDenial] on an [McpTool] cannot be filed as the REST endpoint files it: it is not the only declaration, the tool has no [RequirePermission], its entity type or attempted text is blank, the entity id names no required Guid argument, or the tool declares no required argument of a declared model, typed as the host declared it
APILITE035 | ApiLite | Error | A model gate on an [McpTool] (a host gate, a runtime role attribute, or a permission on a tool whose model has a parent) cannot be asked as the REST endpoint asks it: the tool declares no required argument of the declared model, typed as the host declared it, or the role attribute is no gate the host declared
APILITE040 | ApiLite | Error | A declared model route token on an action that authenticates nobody
APILITE041 | ApiLite | Error | A validation attribute's ErrorMessage is not a valid template for its kind (an unknown placeholder or one the kind does not take, an unbalanced brace, empty braces, a format specifier, or a text that is empty or only white space) or its Code does not match `^[A-Za-z][A-Za-z0-9_.-]*$`, so the rule is not emitted
APILITE042 | ApiLite | Error | A validation attribute of a strict kind is on a member of a type it does not take (a numeric bound on a string, for instance), so the rule is not emitted; an attribute of the four existing kinds on a type it does not take is still ignored without a report
APILITE050 | ApiLite | Error | A class carrying [ApiController] declares no public instance constructor (a private, protected or internal constructor only, or a static class), so the generated endpoints cannot construct it and none of its actions is mapped
APILITE054 | ApiLite | Error | A model or a gate is declared more than once with [assembly: ApiLiteModel] or [assembly: ApiLiteGate], so every declaration of it is dropped and no gate is emitted from it
APILITE055 | ApiLite | Error | A model token is blank, is not an identifier, or is shared by two different models, so every model with that token is dropped
APILITE056 | ApiLite | Error | A host method named by [assembly: ApiLiteModel] (Reach, ParentOf, Permission, Resolve) or by [assembly: ApiLiteGate] (Method) is missing or does not have its expected signature, or the Parent, ParentOf and Permission members of a model do not agree, so the declaration is dropped and no gate is emitted from it
APILITE057 | ApiLite | Error | A Parent of a model or a Model of a gate names a model that no [assembly: ApiLiteModel] declares, so the declaration is dropped
APILITE058 | ApiLite | Error | The Parent declarations of some models form a cycle, so none of these models has a root and they are dropped
APILITE059 | ApiLite | Error | The facts type of [assembly: ApiLiteFacts] has no accessible static Of(HttpContext) that returns it, or lacks a settable member named after the token of a declared model, with its first letter in upper case, of the model's id type made nullable, so the facts declaration is dropped
APILITE060 | ApiLite | Error | The method of [assembly: ApiLiteDenialAudit] is missing, is not an accessible instance method that returns Task, has a parameter that is none of actor, entityType, entityId, attempted or a model token, has the wrong type for its name, or lacks one of actor, entityType, entityId and attempted, so the declaration is dropped
APILITE061 | ApiLite | Error | The method of [assembly: ApiLiteWriteAudit] is missing, is not an accessible instance method that returns Task, has a parameter that is none of actor, entityType, entityId, action or a model token, has the wrong type for its name, or lacks one of actor, entityType, entityId and action, so the declaration is dropped
