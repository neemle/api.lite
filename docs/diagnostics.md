# Diagnostics

The generators and the analyzer report these diagnostics at build time. `APILITE001`, `APILITE003`, `APILITE030`,
`APILITE031`, `APILITE032`, `APILITE033` and `APILITE048` are warnings (they fail a build that treats warnings as
errors); every other one is an error. The table is taken from the release-tracking file of the generator assembly,
`src/Neemle.ApiLite.Generator/AnalyzerReleases.Unshipped.md`: the severity and the text of each row are the ones in
that file; the numbers follow the history of the package, and `APILITE008` is not used.

| Id | Severity | What it reports |
| --- | --- | --- |
| `APILITE001` | Warning | With ApiLiteJson=stj only: a request-body DTO has no JsonSerializerContext for AOT-safe deserialization |
| `APILITE002` | Error | A route names more than one declared model route token; a route is asked about one model, so keep the one it is about and rename every other route parameter to a name no model declares; a controller that skips resource gates runs no model gate, so it is never reported for it |
| `APILITE003` | Warning | An action route begins with a leading slash on a controller that uses a route prefix (an [ApiController] prefix or Versioned = true), where the slash is dropped when the route is joined to the prefix, so the route is not the absolute path it appears to be |
| `APILITE004` | Error | An action carries the gate attribute of a model that has a parent where the generated model gate does not run, so no gate is emitted at all |
| `APILITE005` | Error | With ApiLiteJson=stj only: an action returns Task<Outcome<T>> in an assembly with no JsonSerializerContext, so the generator cannot serialize T on the OK path |
| `APILITE006` | Error | An action parameter carries a Neemle.ApiLite.Validation attribute, which compiles on a parameter but is read by nothing there; put it on a property of a request body type the generated validator covers (see concepts.md, Which body types are validated, for the property types each attribute checks), or validate in the action |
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
| `APILITE018` | Error | An [AuditPermissionDenial] declaration is not emitted because the action declares it more than once, has no [RequirePermission] or no declared model route token of a model that has no parent on an authenticated action, gives a blank entity type or attempted text, or names an EntityIdRouteParameter that is not exactly one Guid route parameter, or the host declares no [assembly: ApiLiteDenialAudit] service to file the row with |
| `APILITE019` | Error | A [RequirePermission] action of a host that declares a model has no authenticated model gate running for it, and the permission is not listed in assembly metadata Neemle.ApiLite.ModelFreePermissions.v1; a host that declares no model is never reported |
| `APILITE020` | Error | An action carries the gate attribute of a model that has no parent where the generated model gate does not run, so no gate is emitted at all |
| `APILITE021` | Error | An action, or an [McpTool], carries more than one gate attribute, which would require composing questions the generated gate only ever substitutes one of |
| `APILITE022` | Error | An [McpTool] carries no access declaration in a host that declares at least one model (no [McpAccess]), so no access class is known for it; a host that declares no model needs none |
| `APILITE023` | Error | A Resolved [McpAccess] names a kind the resolvable kinds do not cover |
| `APILITE024` | Error | A Resolved [McpAccess] IdArg names no argument the tool declares |
| `APILITE025` | Error | An Unscoped [McpAccess] declares no Reason |
| `APILITE026` | Error | An [McpAccess] declaration carries members its class does not take, lacks ones it needs, or names a model that is not declared or has no Resolve method |
| `APILITE027` | Error | A Bound [McpAccess] Arg names no argument the tool declares |
| `APILITE028` | Error | An [McpTool] publishes every model argument optional and declares no AbsentReason |
| `APILITE029` | Error | The ApiLiteJson build property names neither jsonlite nor stj |
| `APILITE030` | Warning | A request body's type has Neemle.ApiLite.Validation rules but gets no generated validator (declared in a referenced assembly, generic, private, protected, file-local or obsolete as an error, or nested in a generic type or in such a type), so the endpoint accepts it unchecked |
| `APILITE031` | Warning | A public property of a type the ApiLite generators read is one they never saw, because another generator added it after they read the type, so the generated JSON codec, OpenAPI and MCP schemas and validators leave it out |
| `APILITE032` | Warning | A validation rule is on a property the generated validator cannot read (static, an indexer, obsolete as an error, no getter, a getter that is not public or internal or that is internal to another assembly, a property that a member of the same name hides without taking its place in the request body, or a property of an implemented interface whose rule the implementing property does not state), so the rule is not checked and the property's value is accepted unchecked |
| `APILITE033` | Warning | A validation rule is on a member an MCP tool never sets (the tool binds the positional members of a body shape and no other), so the tool does not call the type's validator and none of the rules of that shape is checked |
| `APILITE034` | Error | An [AuditPermissionDenial] on an [McpTool] cannot be filed as the REST endpoint files it: it is not the only declaration, the tool has no [RequirePermission], its entity type or attempted text is blank, the entity id names no required Guid argument, the tool declares no required argument of a declared model whose chain ends at a Guid id, typed as the host declared it, or the host declares no [assembly: ApiLiteDenialAudit] service to file the row with (declare [assembly: ApiLiteDenialAudit(typeof(Service), nameof(Service.Method))], or remove the declaration) |
| `APILITE035` | Error | A model gate on an [McpTool] (a host gate, or a permission on a tool whose model has a parent) cannot be asked as the REST endpoint asks it: the tool declares no required argument of the declared model, typed as the host declared it |
| `APILITE040` | Error | A declared model route token on an action that authenticates nobody |
| `APILITE041` | Error | A validation attribute's ErrorMessage is not a valid template for its kind (an unknown placeholder or one the kind does not take, an unbalanced brace, empty braces, a format specifier, or a text that is empty or only white space) or its Code does not match `^[A-Za-z][A-Za-z0-9_.-]*$`, so the rule is not emitted |
| `APILITE042` | Error | A validation attribute of a strict kind is on a member of a type it does not take (a numeric bound on a string, for instance), so the rule is not emitted; an attribute of the four existing kinds on a type it does not take is still ignored without a report |
| `APILITE043` | Error | A [Pattern] holds a pattern that is null or empty, longer than 1000 characters, or one the .NET NonBacktracking engine does not build (a syntax error, a backreference, a lookahead, a lookbehind, an atomic group, an automaton that is too large, or a compiler host without the engine), so the rule is not emitted |
| `APILITE044` | Error | A [Check] names a method the build cannot resolve for a call (not found, not unique, not static or a static abstract or virtual member, not `static bool M(T)` or `static string? M(T)`, a parameter that does not take the member's type, declared in a generic type, not accessible from the generated code, a method of a referenced assembly that is not public, a method written by a source generator, which this one cannot see and which must be declared in source, a method or holder named with something that is not a C# identifier, or ErrorMessage given with the string? form, which owns the text), so the rule is not emitted. The generated validator calls the method as a direct static call, once for each evaluation, on a value that is present, and an exception it throws is not caught: the exception reaches the host's own error handling. The rule that messages never interpolate request values binds the generated and template messages only: the text a string? method returns is trusted application text, so it must not return request data, and the bool form is the recommended one |
| `APILITE045` | Error | A [Valid] member is on a cycle of nested objects (A to A, or A to B and back to A, through a single member, an element of a collection or an inherited member), which the generated validator does not follow; remove [Valid] on a member of the cycle and check that value in the action, or break the cycle |
| `APILITE046` | Error | The ApiLitePublishValidation or ApiLiteValidationErrors build property holds a value it does not accept |
| `APILITE047` | Error | A body member states a constraint by a validation attribute and by [ApiParam] with two different values; the validation attribute is what is checked and published |
| `APILITE048` | Warning | A body member states the same constraint by a validation attribute and by [ApiParam]; remove it from [ApiParam] |
| `APILITE049` | Error | A constructor parameter carries a Neemle.ApiLite.Validation attribute, which nothing reads there, because the validator reads the attributes of properties only; on a record that makes a property of the parameter write [property: X(...)], otherwise put the attribute on the property that holds the value, or remove it |
| `APILITE050` | Error | A class carrying [ApiController] declares no public instance constructor (a private, protected or internal constructor only, or a static class), so the generated endpoints cannot construct it and none of its actions is mapped |
| `APILITE051` | Error | An [Authorize(Scheme = ...)] list of a REST action names the same scheme twice |
| `APILITE054` | Error | A model or a gate is declared more than once with [assembly: ApiLiteModel] or [assembly: ApiLiteGate], so every declaration of it is dropped and no gate is emitted from it |
| `APILITE055` | Error | A model token is blank, is not an identifier, or is shared by two different models, so every model with that token is dropped |
| `APILITE056` | Error | A host method named by [assembly: ApiLiteModel] (Reach, ParentOf, Permission, Resolve) or by [assembly: ApiLiteGate] (Method) is missing or does not have its expected signature, or the attribute of a gate is a generic class, or the Parent, ParentOf and Permission members of a model do not agree, so the declaration is dropped and no gate is emitted from it |
| `APILITE057` | Error | A Parent of a model or a Model of a gate names a model that no [assembly: ApiLiteModel] declares, so the declaration is dropped |
| `APILITE058` | Error | The Parent declarations of some models form a cycle, so none of these models has a root and they are dropped |
| `APILITE059` | Error | The facts type of [assembly: ApiLiteFacts] has no accessible static Of(HttpContext) that returns it, or lacks a settable member named after the token of a declared model, with its first letter in upper case, of the model's id type made nullable, so the facts declaration is dropped |
| `APILITE060` | Error | The method of [assembly: ApiLiteDenialAudit] is missing, is not an accessible instance method that returns Task, has a parameter that is none of actor, entityType, entityId, attempted or a model token, has the wrong type for its name, or lacks one of actor, entityType, entityId and attempted, so the declaration is dropped |
| `APILITE061` | Error | The method of [assembly: ApiLiteWriteAudit] is missing, is not an accessible instance method that returns Task, has a parameter that is none of actor, entityType, entityId, action or a model token, has the wrong type for its name, or lacks one of actor, entityType, entityId and action, so the declaration is dropped |
| `APILITE062` | Error | A class that implements IAuthorizer also has a public HasPermissionAsync(string, string, Guid?), declared or inherited: ApiLite asks only the two-parameter member and never calls that one itself |
| `APILITE063` | Error | An access attribute is written where nothing reads it, so a call would be served without it: a gate that any assembly declares, a class derived from one, or [RequirePermission] that the served action or [McpTool] method neither carries nor answers (in a referenced assembly, on a declaration a served call passes through); a declared gate or a Bound or Resolved [McpAccess] on a tool that authenticates nobody; a Bound or Resolved [McpAccess] where no tool reads it; [Authorize] behind or below a served method that does not carry it, on a method no served call reads, on a class whose actions and tools do not read it, or on a type an unauthenticated call binds from the request; or [CurrentUser] or [CurrentPat] on a parameter where it is not read, or [CurrentPat] on a parameter that also carries [CurrentUser] |
| `APILITE064` | Error | A served call names, in its route or in the arguments of its tool, a model that the project generating the call does not declare and another assembly does, so its caller is never asked about that model; a controller that skips resource gates, a referenced controller no generator emitted an endpoint for and a tool marked Unscoped with a Reason are not reported |
| `APILITE065` | Error | A gate attribute is written with a named argument, or with a constructor argument other than one string, which never reaches the gate method; caller information, an optional argument at its default and an empty params array are not reported |
| `APILITE066` | Error | A REST request body nests more than 64 levels deep or reaches more than 2000 types |
| `APILITE052` | Error | Two [McpEvent] types declare one event name, compared without regard to case |
| `APILITE053` | Error | An [McpEvent] type declares no access: put [Authorize] or [RequirePermission] on the type |
| `APILITE067` | Error | An [Authorize(Scheme = ...)] list of a REST action has an element that is not a provider name: empty, with whitespace, or with a character other than letters, digits, '.', '_' and '-' |
| `APILITE068` | Error | The payload or arguments schema of an [McpEvent] type cannot be derived |
| `APILITE069` | Error | A protocol cannot carry a declaration: a [Grpc] or [Soap] method with no verb attribute or in a class whose actions REST does not map, a protocol marker under ApiLiteJson=stj, a name the protocol cannot carry or that two declarations give, a signature it cannot serve, or an action whose model gate a protocol request cannot carry the id of |

## APILITE041: an ErrorMessage or a Code a validation attribute cannot use

`[Required]`, `[Email]`, `[Url]`, `[MinLength]`, `[MaxLength]`, `[Minimum]`, `[Maximum]`, `[OneOf]`, `[Pattern]`,
`[MinItems]` and `[MaxItems]` take an `ErrorMessage` and a `Code`. The message is read as a template at build time and
written into the generated validator as a
literal, so a template that cannot be read is refused at the attribute instead of being replaced by the default text of
the kind. One error is reported for each attribute that has a problem, at the attribute, naming the property and the offending token;
when both the `ErrorMessage` and the `Code` are bad, the `ErrorMessage` is the one named. The rule of that attribute is
not emitted, and the other rules of the type are written as usual. A rule the validator reads from a base type is
checked the same way: a bad attribute declared in source on a base class is reported where it is declared; one that is
not (a base closed from a generic declaration, or a base declared in a referenced assembly) is reported at each derived
type that inherits it, naming the base member. An attribute written in this project is not reported again by a type
that only inherits the property from a base of this project that declares it, or that overrides it without a validation
attribute of its own. `[Required]` on a collection that only an
override gives a size rule is reported once, at the `[Required]` attribute, however many types inherit it.

A template is refused when it has:

- a placeholder the attribute does not take: `{Name}` and `{Field}` are taken by every one of the ten, `{Min}` also by
  `[MinLength]`, `[Minimum]` and `[MinItems]`, `{Max}` also by `[MaxLength]`, `[Maximum]` and `[MaxItems]`, `{Values}`
  also by `[OneOf]` and `{Pattern}` also by `[Pattern]`; `{Value}`, `{name}` and `{0}` are none of them;
- a brace with no partner (`{Name`, `no}`); write `{{` and `}}` for a literal brace;
- empty braces (`{}`);
- a format specifier (`{Name:x}`);
- no text at all, or white space only (`ErrorMessage = ""`).

`{Field}` is the name of the member as the caller writes it, and that differs by surface: a REST body is read with the
codec's names, so a REST refusal names the member as the document does (`url` for `URL` under the default naming, the
text of a `[JsonPropertyName]`, the name the `stj` context gives), and an MCP tool argument is the camel-cased member
name (`uRL`). `{Name}` and the default texts name the member as declared, on both. A type with a `{Field}` template
whose two names differ gets a second generated validator, `ValidateRest`, which the REST endpoint calls instead of
`Validate`. So does a type with a `[Valid]` member whose two names differ, and a type that reaches such a type through
`[Valid]` members; no other type changes. A `{Field}` in the text of a rule of a nested object names the member by
its path, one segment for each `[Valid]` member from the body down, joined by `.`, in the names of that surface:
`home_address.zip_code is needed` on a REST body and `homeAddress.postalCode is needed` from `Validate`, which writes
the camel-cased member names. `{Name}` and the default texts carry no path: `Code is required` is the refusal of a
nested `[Required] Code`. A `[Valid]` member that is a collection adds the index of the element, counted from 0
and counting a null element, in brackets after its name: `lines[2].name is needed` from `Validate` and
`the_items[2].zip_code is needed` on a REST body.

A `Code` is refused unless it starts with an ASCII letter and holds ASCII letters, digits, `_`, `.` and `-` only
(`^[A-Za-z][A-Za-z0-9_.-]*$`). An `ErrorMessage` or a `Code` that is not written, or written as `null`, is not set: the
default text of the kind applies and the code is the kind's own. Fix the text, or remove it to take the default.

## APILITE042: a validation attribute on a member of a type it does not take

A validation attribute that is read on some types only (a numeric bound, a pattern, a list size) is checked against the
type of the member it is written on. An attribute on a type it does not take is refused at the attribute instead of being
dropped without a word: one error is reported for each such attribute, naming the attribute, the property, the type of
the member and the types the attribute takes, and the rule of that attribute is not emitted. The other rules of the type
are written as usual. A member of `Nullable<T>` is checked as `T`, since a value that is not there has nothing to
check. A member whose type is an open type parameter (`T`, `T[]`, `List<T>`) has its type checked at the closed type
that inherits it, not at the generic declaration. A bound the attribute cannot use whatever the type is, such as a
negative size bound on a `T[]` or a `List<T>`, which `[MinItems]` and `[MaxItems]` take, is reported at the generic
declaration.
A rule read from a base type is checked the same way: a refusal of an attribute declared in source on a base class is
reported where it is declared; one that is not (a base closed from a generic declaration, or a base declared in a
referenced assembly) is reported at each derived type that inherits it, naming the base member.

A bound is checked the same way: a `(double)` bound of `[Minimum]` or `[Maximum]` that is NaN or an infinity, or that
decimal cannot hold exactly when the member is compared in decimal (an integer type or `decimal`), is one error at the
attribute with the reason in place of the accepted types. Decimal holds a bound exactly when it keeps every digit of the
shortest round-trip text of the bound (`123.45678901234567` and `1E-28` are held; `1E+30`, which is out of range, and
`5.751071823116781E-14`, which needs more than 28 decimal places, are not). A `float` or `double` member takes any
finite bound.

Two more bound reports are the same error, one for each bound, and a bound that has one report has no other. A bound
that is a whole number (written with the `(long)` constructor, or a `(double)` that has no fraction) and lies outside
the range of an integer member is reported with that range as the reason: `[Maximum(300)]` on a `byte`,
`[Minimum(-1)]` on a `uint` or any negative bound on a `ulong`. A bound with a fraction is not reported. A `[Minimum]`
that is above the `[Maximum]` of the same member, or equal to it when either has `Exclusive = true`, leaves no number to
accept and is reported once, at the `[Maximum]`, naming both bounds; two inclusive bounds at equal values are one number
and are accepted. Both reports leave the rule written as it was, and the error fails the build.

A size bound is checked too: a negative bound of `[MinItems]` or `[MaxItems]` is one error with the reason in place of
the accepted types, and no check is written for it. A `[MinItems]` above the `[MaxItems]` of the same member is reported
once, at the `[MaxItems]`, and both rules stay written. Equal size bounds are accepted.

`[MinItems]` and `[MaxItems]` are checked this way (each takes `T[]`, `List<T>`, `IReadOnlyList<T>` and
`IReadOnlyCollection<T>`). `[Minimum]` and `[Maximum]` are checked this way (they take `byte`, `sbyte`, `short`,
`ushort`, `int`, `uint`, `long`, `ulong`, `float`, `double` and `decimal`, and the nullable of each), and so are
`[OneOf]`, `[Pattern]` and `[Url]` (each takes
`string`). A set of `[OneOf]` with no value, and a vocabulary `[ApiParam]` `ValuesFrom` would refuse (not an enum, `[Flags]`, two names for
one value, no member), is one error with the reason in place of the accepted types, and no check is written for it.
`[Valid]` is checked this way too. It takes a class or record class declared in this project, with no type parameters,
that carries at least one validation attribute that is checked (a class whose only rule is another `[Valid]` counts when
that one reaches a checked rule), and an `Optional<T>` of such a class. It also takes a `T[]`, a `List<T>`, an
`IReadOnlyList<T>` or an `IReadOnlyCollection<T>` of such a class (an element annotated as nullable is the same class),
and an `Optional<T>` of one of those: each element is checked in index order and the refusal is the first message of the
first element that has one. A null collection is skipped and an empty collection passes. A null element is skipped
when the element is annotated as nullable (`List<Line?>`) and is refused when it is not (`List<Line>`, also where
nullable reference types are disabled), with `lines[1] must not be null`. `[MinItems]` or `[MaxItems]` on the same
member is checked before its elements, whatever the order of the attributes; the other rules of the member run in the
order of their attributes, so
`[Valid, Check(...)]` checks the elements first and `[Check(...), Valid]` calls the method first. An element is
evaluated once, in the order of its rules, up to the first refusal: a `[Check]` method is called once for it and the
refusal keeps the path of the element. A
member of any other type (a number or its nullable, `string`, an enum, a struct or its nullable, an interface, `object`,
a generic class, any other collection such as an `IEnumerable<T>`, a `HashSet<T>` or a dictionary, a multidimensional
array, an array or a list of arrays or lists, an array or a list of anything but such a class, an `Optional<T>` of any
other type, a `Clearable<T>`), a class of a referenced assembly (the generated validator of this project cannot name an
overload of it) and a class with no checked rule, alone or as the element of an array or a list, are each one error at
the attribute, with the reason, and the rule is not emitted. Give the member a class of this project that carries a
validation attribute (or an array or a list of one), or remove `[Valid]` and check the nested value in the action. A
cycle of `[Valid]` members (`A` to `B` and back to `A`, or `A` to `A`)
is a build error, `APILITE045`, at every `[Valid]` member on the cycle; a cycle that goes through an array or a list is
reported the same way.
`[Valid]` skips a null nested object and does not refuse it: check it in the action. A member is
checked by its declared type, so the extra rules of a derived instance are not run. A nested object in the body of an
MCP tool is not bound: a constructor-bound member is `APILITE007` and a member the tool does not bind is `APILITE033`,
whose validator is not called. In the body of an MCP tool a `List<T>` or an `IReadOnlyList<T>` of positional records is
bound and each element is checked (`entries[2].name is needed`), and an array or an `IReadOnlyCollection<T>` of them is
not bound and is `APILITE007`. A JSON null element of such a list is accepted when the element is annotated as nullable
(`List<Entry?>`) and the action receives it as null, and it is refused by the binder when the element is not. An
element that is a collection of the .NET runtime libraries (`List<List<string>>`) or a nullable of a built-in value
(`List<int?>`) is not bound and is `APILITE007`, and a positional record of the host that implements `IEnumerable<T>`
is bound like a record that does not.

`[Required]`, `[Email]`, `[MinLength]` and
`[MaxLength]` are not: one of them on a member of a type it does not take is ignored, as it always was, and reports
nothing. For a refused type, give the member a type the attribute takes. For refused arguments (a bound, a pair of
bounds, a set), change what the attribute is written with. Removing the attribute clears either.

## APILITE049: a validation attribute on a constructor parameter

The validator reads the attributes of properties only. In `record Body([Required] string Name)` the attribute lands on
the parameter of the constructor, not on the property the record makes of it, so nothing would check `Name`. Each
validation attribute on a parameter of a constructor, primary or explicit (of a record, a record struct, a class or a
struct declared in this project), is therefore one error at the attribute, naming the parameter and the type, whether or
not the type is a request body.

Where a record makes a property of the parameter, write the target: `record Body([property: Required] string Name)`.
Everywhere else (a record that declares that property itself or passes the parameter to its base record, a class, a
struct, an explicit constructor) no property is made of the parameter: the compiler ignores a `property:` or `field:`
target there with the warning CS0657, so an attribute written with one is reported as well. Put the attribute on the
property that holds the value, or remove it.

The parameters of a method are not reported here: `APILITE006` reports one on a parameter of a REST action or of an
`[McpTool]` method, and a parameter of any other method is no input the library reads. There `APILITE006` reports an
ignored `property:` or `field:` target as well. A tool of a referenced library is reported at the host (the project that
declares `[McpToolHost]`), without a source position. An ignored target is not stored in a binary, so the host cannot
see one on a tool of a referenced library. For such a tool, moving the rule to a body type helps only where that type
is declared in a project the generators run in: one left in a library without them gets `APILITE030` and is not
validated.

## APILITE040: a declared model route that authenticates nobody

The generated model gates run after authentication, and authentication is generated only for an action that asks for it:
`[Authorize]` (on the action or its controller), `[RequirePermission]` or a `[CurrentUser]` parameter. A route that
names the token of a declared model (`{orgId}` for a host that declares `orgId`) and asks for none of them would run
with no caller and no model question, so the build refuses it. Add `[Authorize]`, or take the token out of the route. A
token that no model declares is an ordinary route parameter and is not reported.

The route template is read by brace depth, one reader for every consumer (the model gates, this check, the route
parameters, the entity id of an audit and the OpenAPI path parameters):

- A parameter opens at `{` and closes at the `}` that balances it, so a constraint or a default that holds braces of
  its own is one parameter. ASP.NET Core wants such an inner brace doubled (`{id:regex(^[0-9]{{3}}$)}`,
  `{size=a{{b}}c}`) and refuses the template at start-up when it is not (`{id:regex(^[0-9]{3}$)}`). The reader names
  the tokens of those templates too, so that a refused template never hides a token; the test rows that do this are
  labelled scanner-only.
- Its name is what ASP.NET Core reads as the name: the text after the brace and any leading `*`, up to the first `:`,
  `=` or `?` or the closing brace, and a first `:` or `=` belongs to the name. A hyphen, dot, space, `$` or any other
  character is part of it, so `{org-id}` names `org-id` and `{orgId-extra}` names `orgId-extra`, which is not the
  `orgId` token. The forms are `{orgId}`, `{orgId:guid}`, `{orgId?}`, `{orgId=value}`, `{*orgId}` and `{**orgId}`, the
  catch-all last in the template. A word inside a constraint or a default is not a token, so a method parameter of that
  name is not bound from the route.
- A doubled brace (`{{` or `}}`) is literal text and names nothing.
- A `{` that never closes names nothing; the template is then one ASP.NET Core would refuse at start-up.
- The declared model tokens are matched ignoring case, as ASP.NET Core matches route values, so `{OrgID}` is the `orgId`
  token.

`[Authorize]` on a base class is not inherited, on a REST endpoint or here: a derived controller declares its own, and a
route that relies on its base class for authentication is the error. A controller that opts out of the model gates
(`SkipResourceGates`) turns them off on purpose and is outside this check.

## APILITE062: the three-argument HasPermissionAsync

`IAuthorizer` has one member, `HasPermissionAsync(string userId, string permission)`. The generated code asks that
member and never calls a public instance, non-generic method `Task<bool> HasPermissionAsync(string, string, Guid?)` with
no `ref`, `out` or `in` parameter, declared on the class or inherited from a base class; a differently shaped overload
(another return type such as `ValueTask<bool>`, another parameter list, a static method) is not reported and is not
called either. So a check that lived there would stop being asked and the build refuses the class (one error for each
class, record or struct that implements `IAuthorizer`, abstract and nested ones included, and the message names the
assembly of a referenced base). Move the check into the two-argument method, or into a `Permission` method of a model
declared with `[assembly: ApiLiteModel]`, which receives the id of the root (the two-argument method receives none), and
then remove or rename the old method. For an inherited method fix the library, or implement `IAuthorizer` on a class
that does not inherit it. `#pragma warning disable` does not reach this error; `NoWarn` silences it for the whole
project, every authorizer included. It is not reported for an authorizer in an assembly that is not referenced at
compile time, with the package's analyzers off, or with the diagnostic suppressed. See [migrating to model
declarations](migration-model-declaration.md).

## APILITE063, APILITE064 and APILITE065: an access attribute that is not read

A gate is not looked up at run time. The generator reads it once, from the attributes of the served action or
`[McpTool]` method, with what the project that generates the call declares: for a REST endpoint the assembly of the
controller, for a tool the project that declares `[McpToolHost]`. An attribute is a gate when this project, or any
referenced assembly that references the runtime, declares its class with `[assembly: ApiLiteGate]`. A model token is
known the same way, from `[assembly: ApiLiteModel]`. The generating project either honours what is written or the build
fails.

APILITE063 reports:

- a declared gate or `[RequirePermission]` that is not on the served method: on a type, a constructor, an accessor, a
  field, a lambda, a local function, a parameter, a return value, the assembly or module, a `new` method, an explicit
  interface implementation, or under an alias of the class;
- a gate on a served method that the project generating the call does not declare, though another assembly does:
  declare the model and the gate in the project the message names. A project with no `[McpToolHost]` is not asked to
  declare it for its own tools: the host that serves them is;
- a class derived from a declared gate and not declared itself;
- a gate or permission on a declaration behind a served method (one it overrides or implements, its parameters and
  return value included) that the served method does not answer. A gate is answered by any gate of its own that the
  generating project declares, whatever the class and argument, and `[RequirePermission]` by a `[RequirePermission]` of
  its own. A gate does not answer a permission, nor a permission a gate;
- a gate or permission on an override below a served method that is not served itself: nothing runs it, so it is the
  same class with the same argument as the served method carries, or it goes;
- a declared gate or a `Bound` or `Resolved` `[McpAccess]` on a tool that authenticates nobody;
- a `Bound` or `Resolved` `[McpAccess]` on a method that is no tool, behind a served tool that carries no `[McpAccess]`,
  or below a served tool that carries another. The `[McpAccess]` of the served method, of any class, replaces every
  `[McpAccess]` behind it, one of two `Bound` entries included;
- `[Authorize]` on a declaration behind or below a served method that does not carry it, including on a class deriving
  from the class of a public tool or action that it does not override. To serve a public override of an authorized
  method on purpose, declare it with `new`; behind an abstract method or an interface, remove `[Authorize]` from that
  declaration;
- `[Authorize]` on a method, lambda or local function of this project that is neither served nor behind or below a served
  method, such as one mapped by hand: ApiLite protects no call of it;
- `[Authorize]` on a class that its actions and tools do not read. `[Authorize]` on a class covers only the actions and
  tools that class declares. Where no unauthenticated call binds the type, it is silent on a class that declares one, on
  a class that a deriving class with one reads, and on an abstract class. A deriving class that declares none is
  reported on itself, because a verb or `[McpTool]` is not inherited;
- `[Authorize]` on a type, or on a base type of it, that an unauthenticated call binds from the request: it is read from
  the action or tool method and its class only, so the call would run for anybody. This holds for an abstract class and
  for a class that declares its own actions too. Put `[Authorize]` on the action that binds it. Removing it from the
  type is offered only where the type serves no action or tool of its own;
- an access attribute on the route of a record `[ApiController]`: the routes of a record are not mapped, so declare it
  as a class. A record method that is also an `[McpTool]` is served as a tool and is judged like any other tool;
- `[CurrentUser]` or `[CurrentPat]` on a declaration behind or below a served method whose parameter lacks it, and on a
  parameter of anything else: there the parameter gets what its caller passes, for a request body the client's value;
- `[CurrentPat]` on a parameter that also carries `[CurrentUser]`: `[CurrentUser]` takes precedence and `[CurrentPat]`
  is never read. Remove one of them.

In a referenced assembly only the declarations a served call passes through are read: the tool or action method with
its parameters and return value, the methods behind and below it, the attributes of its type, of the base and derived
types and of their interfaces, the constructors of its type with their parameters, the assembly and module attributes
of the assemblies of those types, and the types its parameters bind from the request, with their attributes,
constructors and their parameters, properties with their accessors, base types and interfaces. Other members of a
served type are not passed through and are not read. No position is given, because the attribute is not written in your
project.

APILITE064 reports a served call that names a model another assembly declares and the generating project does not: a
route token of a controller, or the name of a tool argument (a parameter, a member of its body, or an alias). The
endpoint or the tool is generated without the model, so nobody is asked about it. A referenced controller is reported
only when its assembly carries the endpoints the generator writes. Follow the remedy of the message:

- A route is asked about one model. When the route also names a model the generating project declares, rename the other
  route parameter and the action parameter bound from it (the URL does not change), and check access to it in the
  action. ApiLite asks nothing about a renamed value. APILITE002 asks for the same when one project declares both.
- When the route names no model of the generating project, declare the model there, or rename the parameter if it is not
  that model. Where another route of the project names the same token next to a declared one, rename it on that route
  before declaring the model. A public route that names a declared model also needs `[Authorize]` (`APILITE040`).
- `SkipResourceGates` is offered only where the controller has no other action that names a declared model, no tool with
  a `Bound` or `Resolved` `[McpAccess]`, because it removes every default question of the class, and no permission that
  needs a model (`APILITE019`).
- A tool that asks no model yet needs `[Authorize]` before a `Bound` `[McpAccess]` can ask anything; a public one can
  be marked `Unscoped` with a `Reason` instead.
- A tool is asked about each model its `[McpAccess]` entries name. Declaring the model ends the error; add a `Bound`
  `[McpAccess]` to have the caller asked about it, or mark a tool that names no `Bound` model
  `[McpAccess(McpAccessClass.Unscoped, Reason = ...)]`.

APILITE065 reports an argument of a gate that never reaches the gate method: the generated call passes one string
constructor argument of the attribute and nothing else. A caller-information argument, an optional argument left at its
default and an empty `params` array carry nothing and are not reported. A generic gate attribute class is APILITE056,
because its type arguments never reach the gate method either.

A remedy names everything the call then needs, such as `[Authorize]` beside a declaration on a public route or tool.
Removing an attribute is not offered where the declaration it is on is served itself and would lose that check.
`APILITE022` likewise offers only the access classes that build for the tool: a public tool is marked `Unscoped` with a
`Reason` or given `[Authorize]`, and a tool that carries a gate is `Bound` or `Resolved`.

A route is asked about one model and an action carries one gate. Where an action's route already names another declared
model, or the action carries a second gate, the message does not add a model to that route: it offers removing the gate,
or declaring it and putting it on an action of its own, and names any parameter to rename and any `[Authorize]` to add
on the way. A method that is also an `[McpTool]` moves the tool, with the gate, to a method of its own. On a controller
with `SkipResourceGates` the message also says to remove it.

Put the attribute on the served method. For a library, fix the library, add the declaration the message names, or stop
serving the tool or controller (drop the reference or the gate declaration). A class that one reference declares a gate
and another uses for a different purpose is refused as well: declare it, or stop serving that tool or controller.
`NoWarn` also silences your own mistakes and is the last resort.

These places are not read, and nothing reports them:

1. A referenced assembly outside the declarations listed above: no served call passes through it, and you cannot change
   it. A project with no `[McpToolHost]` serves no referenced tool.
2. Private and internal members of a referenced assembly: the compiler does not import them.
3. The output of other source generators, and attributes woven in after compilation: a generator cannot see them.
4. A host's own `Dispatch` override: it is host code and may wrap the generated dispatcher, so ApiLite cannot prove what
   it calls. An attribute written in your project is still reported.
5. `[Authorize]` on a base class: it is not inherited, on a REST endpoint or on a tool. An abstract class, and a base
   class whose deriving class declares the actions, is silent unless an unauthenticated call binds it.
6. `SkipResourceGates` removes the default question on MCP as on REST: it is an explicit opt-out.
7. An attribute class that no assembly declares with `[assembly: ApiLiteGate]`: it is not a gate.
8. A route is asked about the one model it names, and a tool about the models its `[McpAccess]` entries name; another
   argument or body member that names a declared model is not checked, check it in your code.
9. A declaration in an assembly this project does not reference at compile time (`PrivateAssets`, or a tool library
   referenced without it): add the reference.
10. An overridable method that a served method replaces with `new`: `new` states that the served method starts afresh.
11. A tool argument type is read for APILITE064 down to 64 levels and 50000 member paths, and a model named on several
    paths of one tool is reported once for the tool. The schema walk refuses a type nested deeper than 64 levels
    (APILITE007); no other check refuses a type for its width.
12. A gate, a derived gate, `[RequirePermission]` or `[Authorize]` on an unserved method of a reference, and an
    accessor, field, event or enum outside what a served call passes through: the host reads none of them. A gate on a
    base declaration is not a way to publish a contract to hosts; the library that wants the check puts it on the served
    method, and a library whose own build runs the generator is refused for it there.

`[assembly: ApiLiteWriteAudit]`, `[assembly: ApiLiteDenialAudit]` and `[assembly: ApiLiteFacts]` are read per assembly:
one of a referenced assembly does not apply to the calls this project generates. These three diagnostics are computed
from the whole compilation, so an IDE computes them again after each edit. A missing audit declaration is reported when
an action or tool of this project needs it (`APILITE007`, `APILITE018`, `APILITE034`); a missing facts declaration is
not reported.

## Remedies the messages state briefly

- **APILITE004 and APILITE020** say that the gate of an action does not run. A gate runs only on an action that
  authenticates (`[Authorize]`, `[RequirePermission]` or `[CurrentUser]`), on a controller that does not set
  `SkipResourceGates`, whose route names the token of the gate's own model. Make the route name that token, add
  `[Authorize]`, remove `SkipResourceGates`, or remove the gate.
- **APILITE014** is also reported, in a project with no `[McpToolHost]`, for an `[ApiParam]` constraint on a property of
  a REST body, which nothing checks there. State it with the matching validation attribute (`[Minimum]`, `[Maximum]`,
  `[MinLength]`, `[MaxLength]`, `[OneOf]`, `[Email]` or `[Url]`), or remove it.
- **APILITE026 with `declared: none`** is reported for a model that this project does not declare, whether or not a
  referenced library does. The project that declares `[McpToolHost]` reads the declarations of its own compilation, so
  it declares the model itself, with `[assembly: ApiLiteModel]`; the library's declaration does not stand for it. A host
  that has no models needs no `[McpAccess]` on a tool (an `Unscoped` one is accepted and ignored, and a `Bound` or
  `Resolved` one names a model nobody declares: `APILITE026`).
- **APILITE034** needs the denial-audit service the way APILITE018 does:
  `[assembly: ApiLiteDenialAudit(typeof(Service), nameof(Service.Method))]` in the project that declares the host, or no
  `[AuditPermissionDenial]` on the tool. The declaration of a referenced assembly does not apply to it.
- **A gate on an assembly or a module** is read nowhere: a gate is read from a method only. Put it on the served method,
  and where several methods need it, on each of them.
- **A gate derived from a declared gate attribute** is declared itself: write `[assembly: ApiLiteGate]` for the derived
  class, with its model, in the project that generates the call (for a REST endpoint the assembly of the controller, for
  a tool the project that declares `[McpToolHost]`), and put the attribute on the served method. The message says that
  the class derives from the declared attribute and that a gate is matched by its exact class. For a method of a
  referenced assembly that is served as a REST action (alone or also as a tool), which this project cannot change, it
  also names that assembly, as the one that must make the declaration; for a method served only as a tool, which this
  project declares, it names none, whatever else the assembly serves.
- **APILITE033** advises making the member a constructor parameter. For a property that a record inherits from a base
  record, virtual or not, a parameter of that name is not a new property: the compiler warns that it is unread
  (`CS8907`, an error when warnings are errors); there, remove the rule from the body type and check the value in the
  action.
- **JSONLITE001** is the embedded json.lite emitter's report that a member has a type it cannot write: the member is
  left out of the generated codec ([JSON](json.md)). Give it a type the codec can write, or mark it as ignored.

## CS8785: a generator that failed

The compiler reports a source generator that stops with an exception as the warning CS8785 and goes on without its
output and without its diagnostics, so a refusal of this library would disappear with them. The package therefore adds
CS8785 to `WarningsAsErrors`. The compiler cannot limit that to one generator: the failure of another generator of your
project fails the build as well. `<ApiLiteAllowGeneratorFailure>true</ApiLiteAllowGeneratorFailure>` leaves CS8785 a
warning. Fix the failing generator, or remove it, rather than setting it. The pre-compile runner needs no property: it
fails on a failing generator (`PRECOMPILE001`).

The runner also runs the project's other generators ([pre-compile mode](precompile.md#other-generators)) and reports
three warnings of its own about them: `PRECOMPILE010` (a generator of an analyzer assembly cannot be loaded, or needs a
newer compiler), `PRECOMPILE011` (a generator threw) and `PRECOMPILE012` (the other generators' output and ApiLite's do
not settle). The build goes on. Where warnings are errors they fail it; fix the generator, or set
`ApiLitePreCompileReadPeers=false`.

## APILITE019: permissions that need no model

In a host that declares at least one model, a permission named in `[RequirePermission]` is asked about a model: its
check needs the id of a declared model that the generated gate has read, which the route gets from the token of that
model. A permission that needs no model is listed in assembly metadata, and APILITE019 does not apply to it:

```csharp
[assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "audit.read\naudit.export")]
```

The value is the permission names separated by a newline, each non-blank, without leading or trailing space, none twice.
The key is read from the project and from the assemblies it references, and it must be stated exactly once among them: a
list that is stated twice, or that has a blank, padded or repeated name, is ignored as a whole and every permission is
then asked about a model again.

## APILITE030, APILITE031 and APILITE033: a body that is not checked completely

These are warnings about a type the generators read whose generated artifacts do not cover it completely. They report
different things and never the same member:

- **APILITE030**: the generators saw a validation rule on the body type (`[Required]`, `[MinLength]`, `[MaxLength]`,
  `[Email]`, `[Url]`, `[Minimum]`, `[Maximum]`, `[OneOf]`, `[Pattern]`, `[MinItems]`, `[MaxItems]`, `[Check]` or
  `[Valid]` on a property of the type or of a base type, or on a property of an interface it implements) but cannot
  write a validator for the type, so the endpoint accepts the body unchecked. That is the case for a type declared in a
  referenced assembly, a generic type, a
  type the generated code cannot name (private, protected, file-local or obsolete as an error), and a type nested in a
  generic type or in such a type. A `protected internal` or `internal` type is validated. It is reported at the body
  parameter of the action, once for each route the action has. On an MCP tool it is reported at the parameter of a body shape that gets
  no validator too. A rule whose argument or member type the validator cannot use counts as a rule: a refused pattern,
  an invalid `ErrorMessage` or `Code`, a `[Check]` whose method the build cannot resolve for the member, or
  `[Url]`, `[Minimum]`, `[Maximum]`, `[OneOf]`, `[Pattern]`, `[MinItems]`, `[MaxItems]` or `[Valid]` on a member of a
  type it does not take. `[Required]`, `[Email]`, `[MinLength]` or `[MaxLength]` on a type it does not take is no rule.
- **APILITE033**: an MCP tool whose body shape has a validator but a rule on a member the tool does not bind (the tool
  binds the positional members of the shape from its arguments and no other). The tool does not call the validator
  because it does not bind that member, whatever value the member is initialized with and whether or not its rule would
  pass, so none of the rules of that shape is checked, the ones on bound members too. Make the member a constructor
  parameter of the type, or remove the rule and check the value in the action. It is reported at the parameter, naming
  the rules left unchecked and the member.
- **APILITE031**: a member of a type the generators read for any generated artifact (request bodies, the `T` of
  `Task<Outcome<T>>`, MCP argument and result shapes and the types reachable from them) that the generators never saw,
  because another generator added it to the type after they read it; the artifacts generated for that type (JSON codec,
  OpenAPI and MCP schemas, validators) therefore leave it out. The analyzer finds it by comparing the final symbols of
  each type with the manifest the generators wrote, `ApiLite.SeenMembers.g.cs` (assembly metadata
  `Neemle.ApiLite.SeenMembers.v1:<metadata name>`). The three ways to make such a member visible, and where the warning
  stops, are on the page [Generators that work with the ApiLite generators](peer-generators.md).

A body can have APILITE030 and APILITE031 both: a generic body with a `[Required]` rule that a peer generator extends
gets one APILITE030, at the body parameter, and one APILITE031, at the source declaration of the type (the unit test
`UncheckedAndPeerBodyTests`). Neither names the other's member: APILITE030 is about a rule that exists and is not
enforced, APILITE031 about a member that the generated code does not know. APILITE033 is for a type that has a validator
and is never given with APILITE030 for the same parameter.

**Fixing APILITE030.** Validate the body in the action and suppress the warning, or declare the type in the project as a
type that is not generic and that no generic type encloses, public or internal and not obsolete as an error, as is
every type around it, so that a validator is generated for it.

**Suppressing APILITE030.** In the default build the compiler applies `#pragma warning disable APILITE030` around the
action and an `.editorconfig` entry `dotnet_diagnostic.APILITE030.severity = none`. With `ApiLitePreCompile=true` (see
[pre-compile mode](precompile.md)) the generators run in the runner, not in the compiler, and neither applies: the
runner prints APILITE030 for every such body parameter, including one under `#pragma warning disable APILITE030`, and it
is given no `.editorconfig` severities. The runner prints a located diagnostic in the canonical form
`path(line,column): warning APILITE030: message`, so MSBuild reports each one as a build warning, at the default
verbosity and in the warning count (the runner's standard output is at low importance, which does not hide a line in
that form). The package check (consumer K) pins both facts: in the default build a parameter without the pragma gets
one warning and its twin under the pragma gets none; under `ApiLitePreCompile=true` both get one, since the pragma does
not apply there. The runner's build-property filtering does not change this: it concerns the properties given to the
generators, not what the runner prints.

The warning is the runner's and not the compiler's, so only the settings MSBuild applies to a task's warnings reach it.
In that mode `NoWarn` (`<NoWarn>$(NoWarn);APILITE030</NoWarn>`) silences it, and `WarningsAsErrors`,
`MSBuildWarningsAsErrors` or `-warnaserror` turn it into an error. A plain `TreatWarningsAsErrors` does not reach it:
that property is passed to the compiler task alone, which is why it does promote the compiler's own APILITE030 in the
default build. `#pragma warning disable` and an `.editorconfig` severity do not apply to it, as said above. Fixing its
cause, as above, removes it in every mode. APILITE031 is reported by an analyzer that stays in the compiler in every
mode, so its `#pragma` and `.editorconfig` apply in all of them.

## APILITE032: a rule on a property the validator cannot read

The cases are listed in [Which body types are validated](concepts.md#which-body-types-are-validated). Three things
about the report:

- A rule that a member of the same name hides is reported at each validated type below the hiding one, not once.
- A public property takes the place of a base property of its JSON name whether or not it can be read: a `new` property
  with a private getter, or with none, drops the rules of the base property and draws no `APILITE032`.
- A validation attribute on an indexer of an interface is reported twice, at the interface and at the implementing type.

## APILITE043: a Pattern the validator cannot use

`[Pattern(regex)]` is checked at build time by building the regular expression with the options and the match timeout
the generated validator builds it with: the .NET NonBacktracking engine with `CultureInvariant`. A pattern that is
refused is one error at the attribute, naming the property and the reason, and its rule is not emitted, so a pattern
the engine does not take never reaches run time as a failed type initializer. The reason is the engine's own message;
a control character or a line separator in it is written as `\uXXXX`.

A pattern is refused when it is null or empty (`pattern is empty`; a pattern of white space is a pattern and is taken),
when it is longer than 1000 characters, when it is not a regular expression, and when it uses what the engine has no
automaton for: a backreference, a lookahead or lookbehind, an atomic group, a conditional, a balancing group or `\G`.
The engine also refuses a pattern whose automaton is too large, which a short pattern can be: `^.{0,5000}$` is
refused and `^.{0,1000}$` is taken. On a compiler host without the engine every pattern is refused: there is no
fallback that checks the syntax only. Change the pattern, or remove the attribute and check the value with code.

On a member whose type holds a type parameter (`T`, `T[]`, `List<T>`) the error is reported at the declaration, also
when no type closes it. Suppressing `APILITE043` with `NoWarn` builds the application without that rule, so the rule
does not check the value.

## APILITE044: a Check the build cannot resolve

`[Check(nameof(Method))]` names a static method on the type that declares the member, and `[Check(typeof(Holder),
nameof(Method))]` names one on another type. The build finds the method, and the rule carries its holder, its name and
its form. The attribute is refused, with one error at the attribute naming the member and the reason, and its rule is
not emitted, when the method is:

- not found (the holder and its base classes, up to 256 types, declare no method of that name; a method written by
  another source generator is not visible to this one, so it must be declared in source; a method of a referenced
  assembly is read through that assembly's public members only; a name with a `.` in it is not a method name, write
  `Check(typeof(Holder), nameof(Holder.Method))`), or not unique (two methods of the name, an overload or a `ref`
  variant included), or an instance method, or a static abstract or static virtual member of an interface;
- not `static bool M(T)` or `static string? M(T)`: another return type, another number of parameters, a generic method, or
  a `ref`, `out` or `in` parameter;
- taking a parameter that does not accept the member's value: the parameter is the member's type, a base class or an
  interface of it, `object`, or the `Nullable` of a value type the member is. The value is the member's own, or the one
  inside an `Optional<T>` or a `Clearable<T>`. On a member whose type holds a type parameter it is judged at the closed
  type that inherits it;
- declared in a generic type, or on a holder that is generic, or not accessible from the generated code (private,
  protected, file-local, obsolete as an error, nested in such a type, or internal to another assembly that grants no
  access);
- a `string?` method written with `ErrorMessage`: the method returns the text, so it owns the message.

The generated validator calls a resolved method as a direct static call on the holder, by name, with the value of the
member: no reflection and no delegate. The method is called once for each evaluation, in the order the attributes are
declared, and on a value that is present: every plain member, a `null` included (use `[Required]` to refuse it, and a
method with a parameter that is not nullable is still called with `null`), the value inside an `Optional<T>` when it is
present and not `null`, and the value inside a `Clearable<T>` when it is set. A `bool` method that returns `false`
refuses the request with the message of the rule (`ErrorMessage`, else `{Name} is not valid`), and a `string?` method
that returns a text refuses it with that text, an empty one included. The warnings of an obsolete method are kept out of
the generated file.

An exception the method throws is not caught. It is not turned into a valid value or into a refusal: it leaves the
validator and reaches the host's own error handling, as an exception of the action would. With the host in the
Production environment the answer is the host's generic error response (a 500 with no body on a host that adds no
handler of its own), over REST and over an MCP tool alike, and neither the message nor the stack of the exception is in
it. In the Development environment the developer exception page shows the exception, as it does for any unhandled
exception; that is the host's behaviour, and not a contract of the library. Write a method that does not throw for the
values a request can carry, `null` included.

A method or holder named in the metadata of a referenced assembly with something that is not a C# identifier (a name
with a space, a dot or a formatting character, or nested more than 256 levels deep) is refused here too, so that no
such text reaches the generated file. The rule that messages never interpolate request values binds the generated and
template messages only: the text a `string?` method returns is trusted application text, written verbatim into the
refusal (and escaped like every other message), so returning request data discloses it. The `bool` form is the
recommended one. Suppressing `APILITE044` with `NoWarn` builds the application without that rule.

## APILITE045: a [Valid] member on a cycle of nested objects

The generated validator does not follow a `[Valid]` member whose nested object leads back to the type that holds it,
so each such member is one error: at its `[Valid]` attribute, or at the type that holds the member when the attribute is
not written in the sources of this project. The message names the shortest path back, for instance
`Shop.Order.Lines -> Shop.Line.Order -> Shop.Order`. A cycle counts through a single member, through an element of an
array or a list (nullable or not), through an `Optional<T>` and through a member inherited from a base class. Two paths
that meet in one type (`A` to `B` and to `C`, both of them to `D`) are not a cycle and are cascaded on both.

Remove `[Valid]` on a member of the cycle and check that value in the action, or break the cycle. Suppressing
`APILITE045` with `NoWarn` builds the application with validators that do not check the nested objects behind these
members; a null element is still refused where the element type is not nullable.

## APILITE046: a validation build property holds a value it does not accept

`ApiLitePublishValidation` takes `true` or `false` and `ApiLiteValidationErrors` takes `first` or `list`, in any case
and with spaces around them; a property that is not set, empty or blank is its default (`false`, `first`). Any other
value is reported once for each property, the message naming the property, the value, the accepted values and the
default, which is used.

Remedy: set the property to one of the accepted values, or remove it.

## APILITE014: an [ApiParam] on a property that nothing reads

In a project with no `[McpToolHost]`, `APILITE014` on a property of a REST body means that its `[ApiParam]` constraint
was checked by nothing. State the constraint with a validation attribute, for example `[MaxLength(3)]`, and keep
`[ApiParam]` for the description only, or remove it.

## APILITE047 and APILITE048: one constraint stated twice on a body member

On a property of a body record, `Minimum`, `Maximum`, `MinLength`, `MaxLength`, `Values` or `ValuesFrom` and `Format`
of `[ApiParam]` have a twin in `[Minimum]`, `[Maximum]`, `[MinLength]`, `[MaxLength]`, `[OneOf]`, `[Email]` (the format
`email`) and `[Url]` (the format `uri`). The validation attribute is what is checked and published; nothing of the
`[ApiParam]` constraint is emitted. Bounds are compared as numbers (an exclusive bound always differs), sets exactly,
their order and repeats aside. Two values are `APILITE047`, an error; the same value is `APILITE048`, a warning.

A tool that calls the shape's validator accepts an `[ApiParam]` whose every constraint has a twin. In a project with no
`[McpToolHost]`, a constraint with no twin on a property of a REST body is `APILITE014`: nothing would check it.
Only the properties of the root body type, inherited ones included, are reported this way; the properties of a nested
object or of an element are not.

Remedy: remove the constraint from `[ApiParam]` and keep the validation attribute.

## APILITE066: a request body nested too deep

The OpenAPI generator describes a request body with the type of the action's parameter and, from it, every type its
members reach. The walk describes 64 levels, the body type being the first and each member type, array or list item and
dictionary value one level below its holder, and at most 2000 distinct types of one controller. Where it stops it writes
`{}` and reports the body, the member and the type, and the report is an error that refuses the build, once for each
body parameter that reaches the place where the walk stopped, naming that body (`The request body
'Host.Orders.Create(body)' reaches 'Host.Node<T>' through 'Node.next' more than 64 levels deep, ...`); bodies that share
a type each get their own report. A chain of 63 or 64 distinct records is described; the type at the 65th level is
reported. A type that holds itself with a deeper type argument at each step (`record Node<T>(Node<List<T>> Next)` as
`Node<int>`) never ends, because each step is a new type, so it always reaches the limit; a plain chain of distinct
types ends, and is reported only when it is deeper than the walk goes.

json.lite has a limit of its own on the nesting of the types it writes: a path of more than 64 closed types is refused
by the codec as `JSONLITE001`, which names the type. Every closed type on the path counts, a list or a dictionary around
a record and the type of the last member (a `string` too, when the codec has not met it earlier in the walk) included,
so under json.lite a chain of 64 records whose last member is such a type is refused by the codec although the document
would describe it, and a chain of 63 builds. The two limits are separate and each is reported with its own id; under
`ApiLiteJson=stj` only the walk above applies, and 63 and 64 records build.

Two texts say why the walk stopped. At 64 levels the text says the body is deeper than the walk goes and that a type
that nests itself with a deeper type argument at each step never ends. At 2000 distinct types the text says the
controller's bodies reach more than 2000 types: either the body is that wide or it nests itself and never ends, and it
gives the remedies for both.

Remedy: for a body that nests, give the action a body type that does not nest itself with a deeper type argument at each
step, for example a list or a record of fixed depth. For a body that is only wide, split the action into actions that
take a part of the body each, or leave out the members the request does not carry (a `[JsonIgnore]` member is not
described). When the type is declared in a referenced assembly the message names it (`'Node' is declared in assembly
Shop`): that assembly cannot be changed here, so take a body type of your own in the action and map it to the library's
type, or ask the owner of that assembly to remove the nesting or narrow the type.

## APILITE051 and APILITE067: a Scheme list the build refuses

`[Authorize(Scheme = "a,b")]` lists the providers, by name, that may authenticate the caller of an action. The list is
split on `,` and nothing is trimmed or case-folded, so `"a, b"` holds the element `' b'`. APILITE067 reports an element
that is not a provider name (empty, with whitespace, or with a character other than letters, digits, `.`, `_` and `-`);
APILITE051 reports a name written twice. Both are reported for REST actions. Whether a listed name is a registered
provider is not known at build time: `MapApiLite` refuses to start when it is not, on REST and on MCP.

Remedy: write each provider name once, separated by `,` alone, for example `"key,jwt"`.

## APILITE052, APILITE053 and APILITE068: event type declarations

The three are reported in the project of the `[McpToolHost]`, for the `[McpEvent]` types it registers, its own and
those of the assemblies it references.

- APILITE052: two types declare one event name. Names are compared without regard to case and nothing else is changed:
  a space, a soft hyphen or another composition of an accented letter makes another name. Remedy: give each type a name
  of its own.
- APILITE053: a type declares no access. Remedy: put `[Authorize]` (any signed-in caller) or `[RequirePermission("p")]`
  on the type.
- APILITE068: the payload record, or the record named by `Arguments`, cannot be described as a JSON schema; the message
  carries the reason. Remedy: the ones an `[McpEnvelope]` record has.

Suppressing a report does not remove the declaration. Where Events are on, the application still refuses to start,
with no event type of the declaring host registered.

## APILITE069: a protocol cannot carry a declaration

A method marked `Neemle.ApiLite.GrpcAttribute` or `Neemle.ApiLite.SoapAttribute` is a declaration for the gRPC or SOAP
protocol. This version of the package ships neither attribute and serves neither protocol; the generator already reads
the two names and refuses what no protocol can carry. The message names the method, the protocol and the reason:

- the method carries no `[Get]`, `[Post]`, `[Put]` or `[Delete]`, so it is no REST action;
- REST maps no action of the method's class: the class carries no `[ApiController]`, or it is a record;
- the `ApiLiteJson` build property is `stj`. A protocol stands on the json.lite path, the default;
- the routes of the action ask about different models (`[Get("{orderId}/notes")]` beside `[Put("notes")]`, or beside
  a route that names another model): a protocol request has no route, so it cannot say which of them it means;
- another field of the request has the name of the id the model gate asks about, as a body member `OrderId` of an
  action routed `{orderId}` has: one request cannot carry both;
- the routes of the action bind its arguments differently: a parameter is a route token on one and a query value on
  another, or a token may be left out on one and not on another, or has another default;
- a route constrains a token the request carries with a rule only REST's router checks, as `{id:int:min(1)}` does.
  The constraint that names the parameter's own type (`guid`, `int`, `long`, `bool`, `datetime`, `decimal`, `double`,
  `float`) and `required` are checked by the reading itself and are taken.

The last four concern the protocols alone: REST serves such an action.

The report is made at the marker, in the project whose sources carry it, and the pre-compile runner makes the same one.

A marked REST action is also refused where its declaration or one of its names cannot be carried. The message names the
action or the controller:

- it returns `IResult` or `IAsyncEnumerable<T>`, takes `HttpContext`, or reads or answers a type REST's JSON codec
  cannot;
- a service, operation, package, SOAP namespace, message, type, enum value or field name is no name of the protocol. In
  gRPC each is a protobuf identifier and each segment of the package starts with a letter; in SOAP a service and an
  operation name are ASCII XML names, a namespace is an absolute URI of ASCII characters, and a type or field name is an
  XML name;
- two classes give one service name, or two methods of a class give one operation name;
- two fields of one gRPC message have one protobuf JSON name, as `order_id` and `orderId` do, or two values of one enum
  are one value name to protobuf, as `mW` and `MW` are;
- one name is given twice in a gRPC package or a SOAP service: two request or response names, or a type named like one,
  or two types of one name (two closings of a generic type included). An operation or a service is renamed on its
  marker. No marker names a type: where two types collide, rename one, or declare a type of its own where one is a
  closing of a generic type.

The names are these. A gRPC package is the assembly name in lower case, each character outside `a-z 0-9 _ .` written
`_`; a service is the controller class without `Controller`; a method or operation is the action method. A SOAP
namespace is `urn:<package>:<Service>` and a SOAP action `<namespace>/<Operation>`. A gRPC method has the messages
`<Service><Method>Request` and `<Service><Method>Response`, a SOAP operation the elements `<Operation>` and
`<Operation>Response`. A type keeps its own name; where the members of its request and its result side differ, the
request side is `<Name>Input`. They differ where a member is on one side only, or has another value, default or pinned
field number; their order and their validation rules do not count. A gRPC enum value is `<Enum>_<Member>`. The optional
arguments of the markers (`[Grpc(method)]`,
`[Soap(operation)]`) and of the class attributes `[GrpcService(package, name)]` and
`[SoapService(namespace, name)]` replace the defaults; these are read by name, and the package ships none of them yet.

In pre-compile mode a project whose marked actions get no operation call ends the build with `PRECOMPILE002`. The
generator writes that file for a marked action that the first list above does not refuse, whose class has a public
constructor, that answers `Outcome<T>` and takes no request body.
