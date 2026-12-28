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
    string? Schemes = null);

internal sealed record EndpointDenialAudit(
    string EntityType, string Attempted, CsExpression EntityId, string? EntityIdParameter = null);

internal static class EndpointEmit
{
    internal static readonly CsExpression Ctx = Cs.Id("ctx");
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
        var mapped = Cs.Id("app").Member("Map" + a.Verb).Call(Cs.Literal(a.Route), handler);
        return Cs.Statement(a.Schemes is { } schemes ? Restricted(mapped, schemes) : mapped);
    }

    // The action's restriction is endpoint metadata: the provider step reads it before it picks a principal.
    private static CsExpression Restricted(CsExpression mapped, string schemes) =>
        mapped.Member("WithMetadata").Call(New(Global("Neemle.ApiLite.AuthorizeAttribute")) with
        {
            Initializer = McpToolEmit.Initializer(Cs.Assign(Cs.Id("Scheme"), Cs.Literal(schemes))),
        });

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
        if (CurrentUserEmit.Takes(b, a)) yield return CurrentUserEmit.Refusal(Uid);
        if (b.ActorEnter.Length > 0)
            yield return new CsStatement(StatementKind.UsingDeclaration)
            {
                Resource = Cs.Var("__actor", Cs.RawExpression(b.ActorEnter).Call(CurrentUserEmit.Id)),
            };
        if (a.Hook is not { } hook) yield break;
        if (a.DenialAudit?.EntityIdParameter is { } entityId)
            foreach (var statement in RouteBinding.Audit(entityId)) yield return statement;
        foreach (var statement in ModelHook(b, hook)) yield return statement;
    }

    internal static string AuditLocal(string token) => "__ea_" + token;

    private static string IdLocal(string token) => "__" + token;

    private static string AccessLocal(string token) => "__" + token + "Access";

    private static string ParentLocal(string token) => "__" + token + "Parent";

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

    private static CsExpression Question(ModelHookPlan hook, Dictionary<string, CsExpression> ids)
    {
        var arguments = new List<CsExpression> { CurrentUserEmit.Id, ids[hook.Own.Token] };
        if (hook.Argument is { } argument) arguments.Add(Cs.Literal(argument));
        return Cs.Id(AccessLocal(hook.Own.Token)).Member(hook.Question!).Call(arguments.ToArray()).Await();
    }

    private static IEnumerable<CsStatement> ModelHook(ApiLiteBindings b, ModelHookPlan hook)
    {
        var own = hook.Own;
        var ids = HookIds(hook);
        foreach (var statement in RouteBinding.Id(IdLocal(own.Token), own.Token, own.IdType)) yield return statement;
        if (hook.Question is not null || own.Methods.ParentOf is not null)
            yield return Cs.Var(AccessLocal(own.Token), Service(ModelHooks.Plain(own.Service)));
        if (hook.Question is not null) yield return Refuse(Cs.Unary(CsOperator.Not, Question(hook, ids)), Forbidden(b));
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

    private static CsStatement PermissionCheck(ApiLiteBindings b, EndpointAction a, string permission)
    {
        if (a.Hook is { } hook) return HookPermission(b, a, hook, permission);
        return Refuse(Cs.Unary(CsOperator.Not, PlainQuestion(permission)), Forbidden(b));
    }

    private static CsExpression PlainQuestion(string permission) =>
        Service("Neemle.ApiLite.IAuthorizer").Member("HasPermissionAsync").Call(Uid, Cs.Literal(permission)).Await();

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
            ? Service(ModelHooks.Plain(root.Service)).Member(method)
                .Call(CurrentUserEmit.Id, ids[root.Token], Cs.Literal(permission)).Await()
            : PlainQuestion(permission);
        return Cs.If(Cs.Unary(CsOperator.Not, allowed), Cs.Body(denied.ToArray()));
    }

    private static CsExpression HookAudit(
        ModelHookPlan hook, Dictionary<string, CsExpression> ids, EndpointDenialAudit audit)
    {
        var declared = hook.Audit!;
        var arguments = declared.Parameters.Select(p => p.Kind switch
        {
            AuditParameterKind.Actor => CurrentUserEmit.Id,
            AuditParameterKind.EntityType => Cs.Literal(audit.EntityType),
            AuditParameterKind.EntityId => audit.EntityId,
            AuditParameterKind.Attempted => Cs.Literal(audit.Attempted),
            _ => ids.TryGetValue(p.Model!, out var id) ? id : CsEmit.Unnamed(p),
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
        var number = queryType is "double" or "float" or "decimal";
        if (number)
            yield return SuppliedOnce(
                QueryValues(name), required ? QueryRequiredError(name, queryType) : QueryInvalidError(name, queryType));
        foreach (var statement in QueryRead(name, queryType, required)) yield return statement;
        if (!number && queryType != "multi") yield return SuppliedOnce(QueryValues(name), ApiParams.Repeated(name));
    }

    private static CsStatement SuppliedOnce(CsExpression values, string message) => Refuse(
        Cs.Binary(CsOperator.GreaterThan, values.Member("Count"), Cs.Literal(1)), Text(Error(message), 400));

    private static CsExpression QueryCollection => Ctx.Member("Request").Member("Query");

    private static CsExpression QueryValues(string paramName) => Index(QueryCollection, Cs.Literal(paramName));

    private static string QueryInvalidError(string paramName, string queryType) =>
        $"query parameter '{paramName}' must be a valid {queryType}";

    private static IEnumerable<CsStatement> QueryRead(string name, string queryType, bool required)
    {
        if (queryType is not ("string" or "multi"))
            yield return AsSent(
                QueryText(name),
                required ? QueryRequiredError(name, queryType) : QueryInvalidError(name, queryType));
        if (!required)
        {
            yield return Cs.Var(name, QueryValue(name, queryType));
            if (queryType is not ("string" or "multi"))
                yield return Unparsed(name, QueryText(name), QueryInvalidError(name, queryType));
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
            yield return SuppliedOnce(value, ApiParams.Repeated(name));

        var subject = "__cv_" + name;
        var refusals = Conditions(Cs.Id(subject), name, queryType, doc)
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

    // What refuses a value of a parameter with [ApiParam] constraints, and the text of each refusal: the one source for
    // the endpoint and for the MCP tool of the same method.
    internal static IEnumerable<(CsExpression Condition, string Message)> Conditions(
        CsExpression subject, string name, string? queryType, ApiParamDoc doc)
    {
        var checks = Global("Neemle.ApiLite.ApiParamChecks");
        if (doc.Format is { } f)
            yield return (
                Cs.Unary(CsOperator.Not, checks.Member("IsFormat").Call(subject, Cs.Literal(f))),
                name + " must be " + ApiParams.FormatProse(f));

        foreach (var rule in ValidationRules.FromApiParam(name, doc))
            yield return rule.Kind switch
            {
                ValidationKinds.OneOfKind => (
                    Cs.Unary(CsOperator.Not, checks.Member("InSet")
                        .Call(subject, InferredArray(rule.Args.Select(v => Cs.Literal(v))))),
                    ValidationEmit.Message(rule, new TemplateValues { Name = name, Values = rule.Args })),
                ValidationKinds.MinLengthKind => (
                    Cs.Binary(CsOperator.LessThan, subject.Member("Length"), Number(doc.MinLength!.Value)),
                    ValidationEmit.Message(rule, new TemplateValues { Name = name, Min = doc.MinLength.Value })),
                ValidationKinds.MaxLengthKind => (
                    Cs.Binary(CsOperator.GreaterThan, subject.Member("Length"), Number(doc.MaxLength!.Value)),
                    ValidationEmit.Message(rule, new TemplateValues { Name = name, Max = doc.MaxLength.Value })),
                ValidationKinds.MinimumKind => (
                    Bounded(CsOperator.LessThan, subject, queryType, doc.Minimum!.Value),
                    ValidationEmit.Message(rule, new TemplateValues
                    {
                        Name = name,
                        Min = new BoundText(NumericBounds.Named(queryType, doc.Minimum!.Value)),
                    })),
                _ => (
                    Bounded(CsOperator.GreaterThan, subject, queryType, doc.Maximum!.Value),
                    ValidationEmit.Message(rule, new TemplateValues
                    {
                        Name = name,
                        Max = new BoundText(NumericBounds.Named(queryType, doc.Maximum!.Value)),
                    })),
            };
    }

    // A value equal to the declared bound is inside it: a float is compared with the bound rounded to float, a long and
    // a decimal in decimal when decimal holds the bound (NumericBounds.ExactLiteral), and every other number as a
    // double. A long is not cast to double, which rounds it from 2^53 on. A bound decimal does not hold is beyond its
    // range or finer than its 28 places, where the cast moves no long across it.
    private static CsExpression Bounded(CsOperator refusing, CsExpression subject, string? queryType, double bound)
    {
        if (queryType is "long" or "decimal" && NumericBounds.ExactLiteral(bound) is { } exact)
            return Cs.Binary(refusing, subject, Literal(exact));
        var single = queryType == "float" ? NumericBounds.SingleLiteral(bound) : null;
        return Cs.Binary(refusing, Cast(Cs.Type("double"), subject), single is null ? Number(bound) : Literal(single));
    }

    internal static CsExpression Parsed(string queryType, string variable, CsExpression raw)
    {
        var inv = Global("System.Globalization.CultureInfo").Member("InvariantCulture");
        var integer = Global("System.Globalization.NumberStyles").Member("Integer");
        var real = Global("System.Globalization.NumberStyles").Member("Float");
        CsExpression Dates(string style) => Global("System.Globalization.DateTimeStyles").Member(style);

        return queryType switch
        {
            "guid" => TryParse("System.Guid", variable, raw),
            "bool" => TryParse("System.Boolean", variable, raw),
            "int" => TryParse("System.Int32", variable, raw, integer, inv),
            "long" => TryParse("System.Int64", variable, raw, integer, inv),
            "double" => Finite("System.Double", variable, raw, real, inv),
            "float" => Finite("System.Single", variable, raw, real, inv),
            "decimal" => TryParse("System.Decimal", variable, raw, real, inv),
            "datetime" => Dated("System.DateTime", variable, raw, inv, Dates("RoundtripKind")),
            "dateonly" => Dated("System.DateOnly", variable, raw, inv, Dates("None")),
            _ => raw,
        };
    }

    internal static CsExpression QueryValue(string paramName, string queryType)
    {
        var key = Cs.Literal(paramName);
        var raw = QueryText(paramName);
        var v = "__qv_" + paramName;

        return queryType switch
        {
            "multi" => Global("System.Linq.Enumerable").Member("ToList").Call(
                Global("System.Linq.Enumerable").Member("Select").Call(
                    QueryValues(paramName),
                    Cs.Lambda(Cs.Binary(CsOperator.Coalesce, Cs.Id("__qs"), Cs.Literal("")), Cs.LambdaParameter("__qs")) with { IsStatic = true })),
            "string" => Conditional(QueryCollection.Member("TryGetValue").Call(key, OutVar(v)), Cs.Id(v).Member("ToString").Call(), Cs.Literal(null)),
            _ => Parsed(queryType, v, raw),
        };
    }

    internal static string QueryRequiredError(string paramName, string queryType) =>
        queryType == "string"
            ? $"query parameter '{paramName}' is required"
            : $"query parameter '{paramName}' is required and must be a valid {queryType}";

    private static CsExpression QueryText(string paramName) => QueryValues(paramName).Member("ToString").Call();

    // A route or query value read as anything but text is judged as sent: a padded one is refused before it is parsed.
    internal static CsStatement AsSent(CsExpression raw, string refusal) => Refuse(
        Global("Neemle.ApiLite.ApiParamChecks").Member("IsPadded").Call(raw), Text(Error(refusal), 400));

    internal static CsStatement Unparsed(string local, CsExpression raw, string refusal)
    {
        var sent = Cs.Unary(CsOperator.Not, Global("System.String").Member("IsNullOrEmpty").Call(raw));
        return Refuse(Cs.Binary(CsOperator.AndAlso, CsEmit.IsNull(Cs.Id(local)), sent), Text(Error(refusal), 400));
    }

    private static CsExpression TryParse(
        string type, string variable, CsExpression raw, params CsExpression[] options) =>
        ValueOrNull(type, variable, Attempt(type, variable, raw, options));

    // A text that leaves out a part of its date is not read: .NET would complete it from the server's clock.
    private static CsExpression Dated(
        string type, string variable, CsExpression raw, params CsExpression[] options) =>
        ValueOrNull(type, variable, Cs.Binary(CsOperator.AndAlso,
            Global("Neemle.ApiLite.ApiParamChecks").Member("StatesDate").Call(raw),
            Attempt(type, variable, raw, options)));

    private static CsExpression Finite(
        string type, string variable, CsExpression raw, params CsExpression[] options) =>
        ValueOrNull(type, variable, Cs.Binary(CsOperator.AndAlso,
            Attempt(type, variable, raw, options), Global(type).Member("IsFinite").Call(Cs.Id(variable))));

    internal static CsExpression Attempt(
        string type, string variable, CsExpression raw, params CsExpression[] options) =>
        Global(type).Member("TryParse").Call(new[] { raw }.Concat(options).Append(OutVar(variable)).ToArray());

    private static CsExpression ValueOrNull(string type, string variable, CsExpression read) =>
        Conditional(read, Cs.Id(variable), Cast(Cs.Nullable(GlobalType(type)), Cs.Literal(null)));

    internal static CsExpression RouteValue(string name) =>
        Cs.Binary(CsOperator.Coalesce,
            CsEmit.ConditionalMember(Index(Ctx.Member("Request").Member("RouteValues"), Cs.Literal(name)), "ToString").Call(),
            Cs.Literal(""));

    private static CsExpression Forbidden(ApiLiteBindings b) => Global(b.ApiHelpers).Member("Forbidden").Call();

    private static CsExpression Service(string type) =>
        (Ctx.Member("RequestServices").Member("GetRequiredService") with { TypeArguments = new Values<CsType>(new[] { GlobalType(type) }) }).Call();

    internal static string Error(string message) => ValidationResponse.ErrorBody(message);

    internal static CsExpression Text(string json, int status) => Text(Cs.Literal(json), status);

    internal static CsExpression Text(CsExpression body, int status) =>
        Cs.Id("Results").Member("Text").Call(body, Cs.Literal("application/json"), Cs.Literal(null), Cs.Literal(status));

    internal static CsStatement[] Respond(CsExpression result) =>
        new[] { Cs.Statement(result.Member("ExecuteAsync").Call(Ctx).Await()), Cs.Return() };

    internal static CsStatement Refuse(CsExpression condition, CsExpression result) =>
        Cs.If(condition, Cs.Body(Respond(result)));

    internal static CsStatement Assign(CsExpression target, CsExpression value) =>
        Cs.Statement(Cs.Assign(target, value));

    internal const string JsonLiteHttp = "Neemle.ApiLite.JsonLiteHttp";
    internal const string JsonLiteResult = "Neemle.ApiLite.JsonLiteResult";

    internal static CsExpression GlobalTypeReference(string typeName) => Global(typeName);

    internal static CsExpression Global(string typeName) =>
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

    internal static CsExpression NotNull(CsExpression value) =>
        new CsExpression(ExpressionKind.NullForgiving, "", new Values<CsExpression>(new[] { value }));

    private static CsExpression Index(CsExpression target, CsExpression key) =>
        new CsExpression(ExpressionKind.Index, "", new Values<CsExpression>(new[] { target, key }));

    private static CsExpression Cast(CsType type, CsExpression value) =>
        new CsExpression(ExpressionKind.Cast, "", new Values<CsExpression>(new[] { value })) { Type = type };

    private static CsExpression Conditional(CsExpression condition, CsExpression whenTrue, CsExpression whenFalse) =>
        new CsExpression(ExpressionKind.Conditional, "", new Values<CsExpression>(new[] { condition, whenTrue, whenFalse }));

    internal static CsExpression Is(CsExpression value, CsPattern pattern) =>
        new CsExpression(ExpressionKind.Is, "", new Values<CsExpression>(new[] { value })) { Pattern = pattern };

    internal static CsPattern Bound(string name) =>
        new CsPattern(PatternKind.Recursive) { HasProperties = true, Name = name };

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

    private static CsExpression Number(double value) => Literal(Digits(value));

    private static CsExpression Literal(string text) =>
        new CsExpression(ExpressionKind.Literal, text, Values<CsExpression>.Empty);

    internal static string Digits(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
