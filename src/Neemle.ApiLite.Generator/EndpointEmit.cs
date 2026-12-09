using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Neemle.CSharpComposer.Parsing;

namespace Neemle.ApiLite.Generator;

internal sealed record EndpointAction(
    string Verb,
    string Route,
    string Name,
    bool Authorize,
    bool TenantHook,
    bool ScopeHook,
    bool RequireTenantOwner,
    bool RequireTenantMember,
    string? TenantOwnerOrPermissionKey,
    bool RequireScopeMutate,
    string? Permission,
    EndpointDenialAudit? DenialAudit,
    string Controller,
    IReadOnlyList<string> CtorDeps,
    IReadOnlyList<CsStatement> Bindings,
    IReadOnlyList<CsExpression> CallArgs,
    string? OkJsonContext,
    string? OkTypeName,
    string? OkJsonLiteType = null,
    bool OkStatus = false,
    ModelHookPlan? Hook = null,
    bool PlainPermission = false);

internal sealed record EndpointDenialAudit(string EntityType, string Attempted, CsExpression EntityId);

internal static class EndpointEmit
{
    private static readonly CsExpression Ctx = Cs.Id("ctx");
    private static readonly CsExpression Uid = Cs.Id("__uid");

    internal static string Render(string asmToken, ApiLiteBindings b, IEnumerable<EndpointAction> actions)
    {
        var body = actions.Select(a => Map(b, a)).ToList();
        body.Add(Cs.Return(Cs.Id("app")));
        return CsEmit.Document(CsEmit.GeneratedNamespace)
            .Using("Microsoft.AspNetCore.Builder")
            .Using("Microsoft.AspNetCore.Http")
            .Using("Microsoft.AspNetCore.Routing")
            .Using("Microsoft.Extensions.DependencyInjection")
            .Class(asmToken + "Endpoints").Public().Static()
            .Method(Cs.Type("IEndpointRouteBuilder"), "MapApi").Public().Static()
            .Parameter(Cs.Type("IEndpointRouteBuilder"), "app")
            .Body(body.ToArray()).End()
            .End().Render();
    }

    private static CsStatement Map(ApiLiteBindings b, EndpointAction a)
    {
        var s = new List<CsStatement>();
        if (a.Authorize) s.AddRange(Authenticate(b, a));
        s.Add(Admission(b));
        if (a.Authorize && a.Permission is { } permission) s.Add(PermissionCheck(b, a, permission));
        s.Add(Cs.Var("__c", New(Global(a.Controller), a.CtorDeps.Select(Service).ToArray())));
        s.AddRange(a.Bindings);
        s.Add(Invoke(b, a));
        var handler = Cs.AsyncLambda(Cs.Body(s.ToArray()), Cs.LambdaParameter("ctx", Cs.Type("HttpContext")));
        return Cs.Statement(Cs.Id("app").Member("Map" + a.Verb).Call(Cs.Literal(a.Route), handler));
    }

    // A stage that refuses and has answered nothing leaves the request looking successful: 403, through the bound
    // helper.
    private static CsStatement Admission(ApiLiteBindings b)
    {
        var unanswered = Global("Neemle.ApiLite.AdmissionRefusal").Member("Unanswered").Call(Ctx);
        var answer = Cs.If(unanswered, Cs.Body(Cs.Statement(Forbidden(b).Member("ExecuteAsync").Call(Ctx).Await())));
        var refused = Cs.Unary(CsOperator.Not, Service(b.AdmissionStage).Member("AdmitAsync").Call(Ctx).Await());
        return Cs.If(refused, Cs.Body(answer, Cs.Return()));
    }

    private static IEnumerable<CsStatement> Authenticate(ApiLiteBindings b, EndpointAction a)
    {
        yield return Cs.Var("__uid", Service("Neemle.ApiLite.IAuthenticator").Member("Authenticate").Call(Ctx));
        yield return Refuse(CsEmit.IsNull(Uid), Global(b.ApiHelpers).Member("Unauthorized").Call());
        if (b.ActorEnter.Length > 0)
            yield return new CsStatement(StatementKind.UsingDeclaration)
            {
                Resource = Cs.Var("__actor", Cs.RawExpression(b.ActorEnter).Call(UidGuid())),
            };
        if (a.TenantHook) yield return TenantHook(b, a);
        if (a.ScopeHook) yield return ScopeHook(b, a);
        if (a.Hook is { } hook)
            foreach (var statement in ModelHook(b, hook)) yield return statement;
    }

    private static string IdLocal(string token) => "__" + token;

    private static string AccessLocal(string token) => "__" + token + "Access";

    private static string ParentLocal(string token) => "__" + token + "Parent";

    private static CsExpression ParseId(string idType, CsExpression raw) => ModelHooks.Kind(idType) switch
    {
        IdKind.Text => raw,
        IdKind.Int => Global("System.Int32").Member("Parse").Call(raw, InvariantCulture()),
        IdKind.Long => Global("System.Int64").Member("Parse").Call(raw, InvariantCulture()),
        _ => GuidParse(raw),
    };

    private static CsExpression InvariantCulture() => Global("System.Globalization.CultureInfo").Member("InvariantCulture");

    private static CsExpression StampedValue(string idType, CsExpression nullable) =>
        ModelHooks.Kind(idType) == IdKind.Text ? NotNull(nullable) : NotNull(nullable).Member("Value");

    private static CsExpression HostFacts(string facts) => Global(ModelHooks.Plain(facts)).Member("Of").Call(Ctx);

    private static Dictionary<string, CsExpression> HookIds(ModelHookPlan hook)
    {
        var ids = new Dictionary<string, CsExpression>(System.StringComparer.Ordinal)
        {
            [hook.Own.Token] = Cs.Id(IdLocal(hook.Own.Token)),
        };
        for (var i = 0; i + 1 < hook.Chain.Count; i++)
            ids[hook.Chain[i + 1].Token] = StampedValue(hook.Chain[i + 1].IdType, Cs.Id(ParentLocal(hook.Chain[i].Token)));
        return ids;
    }

    internal static CsExpression HookId(ModelHookPlan hook) =>
        hook.Facts is { } facts
            ? StampedValue(hook.Own.IdType, HostFacts(facts).Member(DeclaredTypes.Pascal(hook.Own.Token)))
            : Cs.Id(IdLocal(hook.Own.Token));

    private static IEnumerable<CsStatement> ModelHook(ApiLiteBindings b, ModelHookPlan hook)
    {
        var own = hook.Own;
        var ids = HookIds(hook);
        yield return Cs.Var(IdLocal(own.Token), ParseId(own.IdType, RouteValue(own.Token)));
        if (hook.Question is not null || own.Methods.ParentOf is not null)
            yield return Cs.Var(AccessLocal(own.Token), Service(ModelHooks.Plain(own.Service)));
        if (hook.Question is { } question)
        {
            var arguments = new List<CsExpression> { UidGuid(), ids[own.Token] };
            if (hook.Argument is { } argument) arguments.Add(Cs.Literal(argument));
            yield return Refuse(
                Cs.Unary(CsOperator.Not, Cs.Id(AccessLocal(own.Token)).Member(question).Call(arguments.ToArray()).Await()),
                Forbidden(b));
        }

        if (hook.Facts is { } facts)
            yield return Assign(HostFacts(facts).Member(DeclaredTypes.Pascal(own.Token)), ids[own.Token]);
        for (var i = 0; i + 1 < hook.Chain.Count; i++)
        {
            var child = hook.Chain[i];
            var parent = hook.Chain[i + 1];
            if (i > 0)
                yield return Cs.Var(AccessLocal(child.Token), Service(ModelHooks.Plain(child.Service)));
            var found = Cs.Id(ParentLocal(child.Token));
            yield return Cs.Var(ParentLocal(child.Token), Cs.Id(AccessLocal(child.Token)).Member(child.Methods.ParentOf!)
                .Call(ids[child.Token]).Await());
            yield return Refuse(CsEmit.IsNull(found), Forbidden(b));
            if (hook.Facts is { } stamped)
                yield return Assign(HostFacts(stamped).Member(DeclaredTypes.Pascal(parent.Token)), ids[parent.Token]);
        }
    }

    private static CsStatement TenantHook(ApiLiteBindings b, EndpointAction a)
    {
        var access = Cs.Id("__tenantAccess");
        var id = Cs.Id("__tenantId");
        CsExpression Owner() => Cs.Binary(CsOperator.NotEqual, access.Member("TenantOwner").Call(id).Await(), UidGuid());
        CsExpression Not(string check, params CsExpression[] args) =>
            Cs.Unary(CsOperator.Not, access.Member(check).Call(args).Await());

        var denied = a.RequireTenantOwner ? Owner()
            : a.RequireTenantMember ? Not("IsTenantMember", UidGuid(), id)
            : a.TenantOwnerOrPermissionKey is { } key
                ? Cs.Binary(CsOperator.AndAlso, Owner(), Not("HasPermission", UidGuid(), id, Cs.Literal(key)))
                : Not("CanAccessTenant", UidGuid(), id);
        return Cs.Block(
            Cs.Var("__tenantId", GuidParse(RouteValue(b.TenantRouteToken))),
            Cs.Var("__tenantAccess", Service(b.TenantAccess)),
            Refuse(denied, Forbidden(b)),
            Assign(Facts(b).Member("TenantId"), id));
    }

    private static CsStatement ScopeHook(ApiLiteBindings b, EndpointAction a)
    {
        var access = Cs.Id("__access");
        var id = Cs.Id("__scopeId");
        var check = a.RequireScopeMutate ? "CanMutateScope" : "CanAccessScope";
        return Cs.Block(
            Cs.Var("__scopeId", GuidParse(RouteValue(b.ScopeRouteToken))),
            Cs.Var("__access", Service(b.TenantAccess)),
            Refuse(Cs.Unary(CsOperator.Not, access.Member(check).Call(UidGuid(), id).Await()), Forbidden(b)),
            Assign(Facts(b).Member("ScopeId"), id),
            Cs.Var("__scopeTenant", access.Member("ScopeTenantId").Call(id).Await()),
            Cs.If(Is(Cs.Id("__scopeTenant"), Bound("__scopeTenantV")),
                Cs.Body(Assign(Facts(b).Member("TenantId"), Cs.Id("__scopeTenantV")))));
    }

    private static CsStatement PermissionCheck(ApiLiteBindings b, EndpointAction a, string permission)
    {
        if (a.Hook is { } hook) return HookPermission(b, a, hook, permission);
        var denied = new List<CsStatement>();
        if (a.DenialAudit is { } audit)
            denied.Add(Cs.Statement(Service("Neemle.ApiLite.IPermissionDenialAudit").Member("RecordAsync").Call(
                New(Global("Neemle.ApiLite.PermissionDenialAudit"),
                    UidGuid(),
                    NotNull(Facts(b).Member("TenantId")).Member("Value"),
                    Cs.Literal(null),
                    Cs.Literal(audit.EntityType),
                    audit.EntityId,
                    Cs.Literal(audit.Attempted))).Await()));
        denied.AddRange(Respond(Forbidden(b)));
        var allowed = Service("Neemle.ApiLite.IAuthorizer").Member("HasPermissionAsync")
            .Call(Uid, Cs.Literal(permission), a.PlainPermission ? Cs.Literal(null) : Facts(b).Member("TenantId")).Await();
        return Cs.If(Cs.Unary(CsOperator.Not, allowed), Cs.Body(denied.ToArray()));
    }

    private static CsStatement HookPermission(
        ApiLiteBindings b, EndpointAction a, ModelHookPlan hook, string permission)
    {
        var ids = HookIds(hook);
        var root = hook.Root;
        var denied = new List<CsStatement>();
        if (a.DenialAudit is { } audit)
            denied.Add(Cs.Statement(HookAudit(hook, ids, audit).Await()));
        denied.AddRange(Respond(Forbidden(b)));
        var allowed = root.Methods.Permission is { } method
            ? Service(ModelHooks.Plain(root.Service)).Member(method).Call(UidGuid(), ids[root.Token], Cs.Literal(permission)).Await()
            : Service("Neemle.ApiLite.IAuthorizer").Member("HasPermissionAsync")
                .Call(Uid, Cs.Literal(permission), ModelHooks.IsGuid(root.IdType) ? ids[root.Token] : Cs.Literal(null)).Await();
        return Cs.If(Cs.Unary(CsOperator.Not, allowed), Cs.Body(denied.ToArray()));
    }

    private static CsExpression HookAudit(
        ModelHookPlan hook, Dictionary<string, CsExpression> ids, EndpointDenialAudit audit)
    {
        if (hook.Audit is not { } declared)
            return Service("Neemle.ApiLite.IPermissionDenialAudit").Member("RecordAsync").Call(
                New(Global("Neemle.ApiLite.PermissionDenialAudit"),
                    UidGuid(),
                    ids[hook.Root.Token],
                    Cs.Literal(null),
                    Cs.Literal(audit.EntityType),
                    audit.EntityId,
                    Cs.Literal(audit.Attempted)));
        var arguments = declared.Parameters.Select(p => p.Kind switch
        {
            AuditParameterKind.Actor => UidGuid(),
            AuditParameterKind.EntityType => Cs.Literal(audit.EntityType),
            AuditParameterKind.EntityId => audit.EntityId,
            AuditParameterKind.Attempted => Cs.Literal(audit.Attempted),
            _ => ids.TryGetValue(p.Model!, out var id) ? id : CsEmit.Default(),
        }).ToArray();
        return Service(ModelHooks.Plain(declared.Service)).Member(declared.Method).Call(arguments);
    }

    private static CsStatement Invoke(ApiLiteBindings b, EndpointAction a)
    {
        var call = Cs.Id("__c").Member(a.Name).Call(a.CallArgs.ToArray()).Await();
        var held = a.OkStatus && (a.OkJsonLiteType is not null || a.OkTypeName is not null);
        var outcome = held ? Cs.Id("__o") : call;
        var status = Cs.Id("__o").Member("OkStatusCode");
        var result = a.OkJsonLiteType is { } okType
            ? Global(b.ApiHelpers).Member("ToResult").Call(outcome, Cs.Lambda(
                new CsExpression(ExpressionKind.New, "", new Values<CsExpression>(
                    held ? new[] { NotNull(Cs.Id("__v")), status } : new[] { NotNull(Cs.Id("__v")) }))
                {
                    Type = Cs.Generic("global::" + JsonLiteResult, GlobalType(okType)),
                },
                Cs.LambdaParameter("__v")))
            : a.OkTypeName is { } ok
            ? Global(b.ApiHelpers).Member("ToResult").Call(outcome, Cs.Lambda(
                held
                    ? Cs.Id("Results").Member("Json").Call(Cs.Id("__v"), Global(a.OkJsonContext!).Member("Default").Member(ok), Cs.Literal(null), status)
                    : Cs.Id("Results").Member("Json").Call(Cs.Id("__v"), Global(a.OkJsonContext!).Member("Default").Member(ok)),
                Cs.LambdaParameter("__v")))
            : call;
        var run = held
            ? Cs.Body(
                Cs.Var("__o", call),
                Cs.Var("__r", result),
                Cs.Statement(Cs.Id("__r").Member("ExecuteAsync").Call(Ctx).Await()))
            : Cs.Body(
                Cs.Var("__r", result),
                Cs.Statement(Cs.Id("__r").Member("ExecuteAsync").Call(Ctx).Await()));
        if (b.UniqueViolationCatch.Length == 0) return new CsStatement(StatementKind.Block) { Body = run };
        var conflict = Cs.Body(Cs.Statement(Text(Error("a record with these values already exists"), 409).Member("ExecuteAsync").Call(Ctx).Await()));
        return Cs.Try(run, new Values<CsCatch>(new[] { Catch(b.UniqueViolationCatch, conflict) }));
    }

    internal static CsCatch Catch(string clause, CsBody body)
    {
        var parsed = Cs.RawBody("try { } " + clause + " { }").Parse(new ParseContext(ParseKind.Statements));
        if (parsed.Root is CsBody { Statements.Count: 1 } parsedBody
            && parsedBody.Statements[0] is { Kind: StatementKind.Try, Catches.Count: 1 } parsedTry)
            return (CsCatch)(parsedTry.Catches[0] with { Body = body }).Detach();
        throw new System.InvalidOperationException("ApiLiteUniqueViolationCatch is not one catch clause: " + clause);
    }

    internal static CsStatement Route(string name, CsExpression value) => Cs.Var(name, value);

    internal static IEnumerable<CsStatement> Query(string name, string queryType, bool required)
    {
        if (!required)
        {
            yield return Cs.Var(name, QueryValue(name, queryType));
            yield break;
        }
        var held = "__q_" + name;
        yield return Cs.Var(held, QueryValue(name, queryType));
        yield return Refuse(CsEmit.IsNull(Cs.Id(held)), Text(Error(QueryRequiredError(name, queryType)), 400));
        yield return Cs.Var(name, queryType == "string" ? Cs.Id(held) : Cs.Id(held).Member("Value"));
    }

    internal static CsStatement Unbound(string typeFull, string name) =>
        Cs.Local(GlobalType(typeFull), name, NotNull(CsEmit.Default()));

    internal sealed record MapValueCheck(string Member, string Name, bool ArrayValues, bool ObjectValues);

    internal static IEnumerable<CsStatement> JsonBody(
        string typeFull, string name, string? jsonContext, string bodyTypeName, bool validate,
        string argumentValidation = "Neemle.ApiLite.McpArgumentValidation", IReadOnlyList<MapValueCheck>? maps = null, bool validateUnderlying = false)
    {
        var value = Cs.Id(name);
        yield return Cs.Local(GlobalType(typeFull), name);
        yield return Refuse(
            Cs.Unary(CsOperator.Not, Global("Microsoft.AspNetCore.Http.HttpRequestJsonExtensions").Member("HasJsonContentType").Call(Ctx.Member("Request"))),
            Text(Error("request body must be JSON"), 400));
        var read = jsonContext is null
            ? (Global(JsonLiteHttp).Member("ReadBodyAsync") with { TypeArguments = new Values<CsType>(new[] { GlobalType(typeFull) }) })
                .Call(Ctx.Member("Request")).Await()
            : Ctx.Member("Request").Member("ReadFromJsonAsync").Call(Global(jsonContext).Member("Default").Member(bodyTypeName)).Await();
        yield return Cs.Try(
            Cs.Body(Assign(value, NotNull(read))),
            new Values<CsCatch>(new[] { Cs.Catch(GlobalType("System.Text.Json.JsonException"), Cs.Body(Respond(Text(Error("invalid JSON body"), 400)))) }));
        yield return Refuse(CsEmit.IsNull(value), Text(Error("request body required"), 400));
        var mapIndex = 0;
        foreach (var map in maps ?? [])
        {
            var refusal = "__mapRefusal" + mapIndex++;
            yield return Refuse(
                Is(Global(argumentValidation).Member("ConfiguredMapBody").Call(
                        Cs.Literal(map.Name), value.Member(map.Member), Cs.Literal(map.ArrayValues), Cs.Literal(map.ObjectValues)),
                    Bound(refusal)),
                Text(Cs.Id(refusal), 400));
        }
        if (!validate) yield break;
        var error = Cs.Id("__verr");
        var message = Global("Neemle.ApiLite.ValidationResponse").Member("ErrorBody").Call(error);
        // A contracts assembly that grants this one InternalsVisibleTo exposes its own internal GeneratedValidation
        // too; the call binds this compilation's class (the one with the overload) and CS0436 says so. The pragma
        // keeps that warning from failing a -warnaserror build.
        yield return PragmaWarning(DirectiveAction.Disable, "CS0436");
        yield return Cs.Block(
            Cs.Var("__verr", Global("Neemle.ApiLite.Validation.GeneratedValidation").Member("Validate").Call(validateUnderlying ? value.Member("Value") : value)),
            Refuse(Is(error, Cs.NotPattern(Cs.ConstantPattern(Cs.Literal(null)))), Text(message, 400)));
        yield return PragmaWarning(DirectiveAction.Restore, "CS0436");
    }

    internal static CsStatement PragmaWarning(DirectiveAction action, string warning)
    {
        var text = "#pragma warning " + (action == DirectiveAction.Disable ? "disable " : "restore ") + warning + "\n";
        var parsed = Cs.RawBody(text).Parse(new ParseContext(ParseKind.Statements));
        if (parsed.Root is CsBody { Statements.Count: 1 } body
            && body.Statements[0] is { Kind: StatementKind.Directive } directive)
            return (CsStatement)directive.Detach();
        throw new System.InvalidOperationException("not one pragma directive: " + text);
    }

    internal static IEnumerable<CsStatement> Checks(string name, string kind, string? queryType, bool required, ApiParamDoc? doc)
    {
        if (doc is null || !doc.HasConstraint) yield break;

        var value = Cs.Id(name);
        var isMulti = kind == "query" && queryType == "multi";
        if (doc.Single && isMulti)
            yield return Refuse(Cs.Binary(CsOperator.GreaterThan, value.Member("Count"), Cs.Literal(1)), Text(Error(ApiParams.Repeated(name)), 400));

        var subject = "__cv_" + name;
        var refusals = Conditions(Cs.Id(subject), name, doc)
            .Select(c => Refuse(c.Condition, Text(Error(c.Message), 400)))
            .ToList();
        if (refusals.Count == 0) yield break;

        if (isMulti)
            yield return Cs.ForEach(subject, value, Cs.Body(refusals.ToArray()));
        else if (kind == "query" && !required)
            yield return Cs.If(Is(value, Bound(subject)), Cs.Body(refusals.ToArray()));
        else
            yield return Cs.Block(new[] { Cs.Var(subject, value) }.Concat(refusals).ToArray());
    }

    private static IEnumerable<(CsExpression Condition, string Message)> Conditions(CsExpression subject, string name, ApiParamDoc doc)
    {
        var checks = Global("Neemle.ApiLite.ApiParamChecks");
        if (doc.Format is { } f)
            yield return (
                Cs.Unary(CsOperator.Not, checks.Member("IsFormat").Call(subject, Cs.Literal(f))),
                name + " must be " + ApiParams.FormatProse(f));

        if (!doc.Values.IsDefaultOrEmpty)
            yield return (
                Cs.Unary(CsOperator.Not, checks.Member("InSet").Call(subject, InferredArray(doc.Values.Select(v => Cs.Literal(v))))),
                name + " must be one of: " + string.Join(", ", doc.Values));

        if (doc.MinLength is { } mn)
            yield return (Cs.Binary(CsOperator.LessThan, subject.Member("Length"), Number(mn)), name + " must be at least " + Digits(mn) + " characters");

        if (doc.MaxLength is { } mx)
            yield return (Cs.Binary(CsOperator.GreaterThan, subject.Member("Length"), Number(mx)), name + " must be at most " + Digits(mx) + " characters");

        if (doc.Minimum is { } mi)
            yield return (Cs.Binary(CsOperator.LessThan, Cast(Cs.Type("double"), subject), Number(mi)), name + " must be at least " + Digits(mi));

        if (doc.Maximum is { } ma)
            yield return (Cs.Binary(CsOperator.GreaterThan, Cast(Cs.Type("double"), subject), Number(ma)), name + " must be at most " + Digits(ma));
    }

    internal static CsExpression RouteParam(ApiLiteBindings b, string paramName, string typeFull, bool tenantHookRan, bool scopeHookRan)
    {
        if (typeFull == "System.Guid" && Same(paramName, b.TenantRouteToken) && tenantHookRan)
            return NotNull(Facts(b).Member("TenantId")).Member("Value");
        if (typeFull == "System.Guid" && Same(paramName, b.ScopeRouteToken) && scopeHookRan)
            return NotNull(Facts(b).Member("ScopeId")).Member("Value");
        var raw = RouteValue(paramName);
        if (typeFull == "System.Guid") return GuidParse(raw);
        if (typeFull == "System.Guid?") return TryParse("System.Guid", "__rt_" + paramName, raw);
        return raw;
    }

    internal static CsExpression QueryValue(string paramName, string queryType)
    {
        var query = Ctx.Member("Request").Member("Query");
        var key = Cs.Literal(paramName);
        var raw = Index(query, key).Member("ToString").Call();
        var v = "__qv_" + paramName;
        var inv = Global("System.Globalization.CultureInfo").Member("InvariantCulture");
        var integer = Global("System.Globalization.NumberStyles").Member("Integer");
        var real = Cs.Binary(CsOperator.BitwiseOr,
            Global("System.Globalization.NumberStyles").Member("Float"),
            Global("System.Globalization.NumberStyles").Member("AllowThousands"));
        CsExpression Dates(string style) => Global("System.Globalization.DateTimeStyles").Member(style);

        return queryType switch
        {
            "multi" => Global("System.Linq.Enumerable").Member("ToList").Call(
                Global("System.Linq.Enumerable").Member("Select").Call(
                    Index(query, key),
                    Cs.Lambda(Cs.Binary(CsOperator.Coalesce, Cs.Id("__qs"), Cs.Literal("")), Cs.LambdaParameter("__qs")) with { IsStatic = true })),
            "string" => Conditional(query.Member("TryGetValue").Call(key, OutVar(v)), Cs.Id(v).Member("ToString").Call(), Cs.Literal(null)),
            "guid" => TryParse("System.Guid", v, raw),
            "bool" => TryParse("System.Boolean", v, raw),
            "int" => TryParse("System.Int32", v, raw, integer, inv),
            "long" => TryParse("System.Int64", v, raw, integer, inv),
            "double" => TryParse("System.Double", v, raw, real, inv),
            "float" => TryParse("System.Single", v, raw, real, inv),
            "decimal" => TryParse("System.Decimal", v, raw, real, inv),
            "datetime" => TryParse("System.DateTime", v, raw, inv, Dates("RoundtripKind")),
            "dateonly" => TryParse("System.DateOnly", v, raw, inv, Dates("None")),
            _ => raw,
        };
    }

    internal static string QueryRequiredError(string paramName, string queryType) =>
        queryType == "string"
            ? $"query parameter '{paramName}' is required"
            : $"query parameter '{paramName}' is required and must be a valid {queryType}";

    private static CsExpression TryParse(string type, string variable, CsExpression raw, params CsExpression[] options) =>
        Conditional(
            Global(type).Member("TryParse").Call(new[] { raw }.Concat(options).Append(OutVar(variable)).ToArray()),
            Cs.Id(variable),
            Cast(Cs.Nullable(GlobalType(type)), Cs.Literal(null)));

    // A route value is matched ignoring case, so a parameter that names the tenant or scope token in other case is it.
    private static bool Same(string name, string token) =>
        string.Equals(name, token, System.StringComparison.OrdinalIgnoreCase);

    private static CsExpression RouteValue(string name) =>
        Cs.Binary(CsOperator.Coalesce,
            CsEmit.ConditionalMember(Index(Ctx.Member("Request").Member("RouteValues"), Cs.Literal(name)), "ToString").Call(),
            Cs.Literal(""));

    private static CsExpression UidGuid() => GuidParse(Uid);

    private static CsExpression GuidParse(CsExpression value) => Global("System.Guid").Member("Parse").Call(value);

    private static CsExpression Facts(ApiLiteBindings b) => Global(b.RequestFacts).Member("Of").Call(Ctx);

    private static CsExpression Forbidden(ApiLiteBindings b) => Global(b.ApiHelpers).Member("Forbidden").Call();

    private static CsExpression Service(string type) =>
        (Ctx.Member("RequestServices").Member("GetRequiredService") with { TypeArguments = new Values<CsType>(new[] { GlobalType(type) }) }).Call();

    private static string Error(string message) =>
        "{\"error\":\"" + message.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";

    private static CsExpression Text(string json, int status) => Text(Cs.Literal(json), status);

    private static CsExpression Text(CsExpression body, int status) =>
        Cs.Id("Results").Member("Text").Call(body, Cs.Literal("application/json"), Cs.Literal(null), Cs.Literal(status));

    private static CsStatement[] Respond(CsExpression result) =>
        new[] { Cs.Statement(result.Member("ExecuteAsync").Call(Ctx).Await()), Cs.Return() };

    private static CsStatement Refuse(CsExpression condition, CsExpression result) => Cs.If(condition, Cs.Body(Respond(result)));

    private static CsStatement Assign(CsExpression target, CsExpression value) => Cs.Statement(Cs.Assign(target, value));

    internal const string JsonLiteHttp = "Neemle.ApiLite.JsonLiteHttp";
    internal const string JsonLiteResult = "Neemle.ApiLite.JsonLiteResult";

    internal static CsExpression GlobalTypeReference(string typeName) => Global(typeName);

    private static CsExpression Global(string typeName) =>
        new CsExpression(ExpressionKind.TypeReference, "", Values<CsExpression>.Empty) { Type = GlobalType(typeName) };

    private static readonly HashSet<string> Keywords = new()
    {
        "bool", "byte", "sbyte", "char", "decimal", "double", "float", "int", "uint", "long", "ulong",
        "short", "ushort", "object", "string", "nint", "nuint", "dynamic",
    };

    internal static CsType GlobalType(string display)
    {
        var at = 0;
        return ParseType(display, ref at, true) is { } type && at == display.Length ? type : Cs.RawType("global::" + display);
    }

    private static CsType? ParseType(string s, ref int at, bool global)
    {
        var start = at;
        while (at < s.Length && s[at] is not ('<' or '>' or ',' or '?' or '[' or ']' or ' ' or '(' or ')')) at++;
        var name = s.Substring(start, at - start);
        if (name.Length == 0) return null;
        var type = Cs.Type(global && !Keywords.Contains(name) ? "global::" + name : name);
        if (at < s.Length && s[at] == '<')
        {
            var arguments = new List<CsType>();
            do
            {
                at++;
                while (at < s.Length && s[at] == ' ') at++;
                if (ParseType(s, ref at, false) is not { } argument) return null;
                arguments.Add(argument);
            }
            while (at < s.Length && s[at] == ',');
            if (at >= s.Length || s[at] != '>') return null;
            at++;
            type = type.Generic(arguments.ToArray());
        }
        while (at < s.Length && s[at] is '?' or '[')
        {
            if (s[at] == '?') { type = type.Nullable(); at++; continue; }
            var rank = 1;
            at++;
            while (at < s.Length && s[at] == ',') { rank++; at++; }
            if (at >= s.Length || s[at] != ']') return null;
            at++;
            type = type.Array(rank);
        }
        return type;
    }

    private static CsExpression New(CsExpression type, params CsExpression[] arguments) =>
        new CsExpression(ExpressionKind.New, "", new Values<CsExpression>(arguments)) { Type = type.Type };

    private static CsExpression NotNull(CsExpression value) =>
        new CsExpression(ExpressionKind.NullForgiving, "", new Values<CsExpression>(new[] { value }));

    private static CsExpression Index(CsExpression target, CsExpression key) =>
        new CsExpression(ExpressionKind.Index, "", new Values<CsExpression>(new[] { target, key }));

    private static CsExpression Cast(CsType type, CsExpression value) =>
        new CsExpression(ExpressionKind.Cast, "", new Values<CsExpression>(new[] { value })) { Type = type };

    private static CsExpression Conditional(CsExpression condition, CsExpression whenTrue, CsExpression whenFalse) =>
        new CsExpression(ExpressionKind.Conditional, "", new Values<CsExpression>(new[] { condition, whenTrue, whenFalse }));

    private static CsExpression Is(CsExpression value, CsPattern pattern) =>
        new CsExpression(ExpressionKind.Is, "", new Values<CsExpression>(new[] { value })) { Pattern = pattern };

    private static CsPattern Bound(string name) => new CsPattern(PatternKind.Recursive) { HasProperties = true, Name = name };

    private static CsExpression OutVar(string name) =>
        new CsExpression(ExpressionKind.Argument, "", new Values<CsExpression>(new[]
        {
            new CsExpression(ExpressionKind.Declaration, name, Values<CsExpression>.Empty),
        })) { ArgumentModifier = ArgumentModifier.Out };

    private static CsExpression InferredArray(IEnumerable<CsExpression> items) =>
        new CsExpression(ExpressionKind.Array, "", Values<CsExpression>.Empty)
        {
            Initializer = new CsExpression(ExpressionKind.Initializer, "", new Values<CsExpression>(items.ToArray())),
        };

    private static CsExpression Number(int value) => Cs.Literal(value);

    private static CsExpression Number(double value) =>
        new CsExpression(ExpressionKind.Literal, Digits(value), Values<CsExpression>.Empty);

    private static string Digits(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Digits(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
