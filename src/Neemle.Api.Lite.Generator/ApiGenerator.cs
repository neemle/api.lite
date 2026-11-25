using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.Api.Lite.Generator;

[Generator]
public sealed class ApiGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var controllers = context.SyntaxProvider
            .ForAttributeWithMetadataName("Neemle.Api.Lite.ApiControllerAttribute",
                static (n, _) => n is ClassDeclarationSyntax,
                static (ctx, _) => ReadController((INamedTypeSymbol)ctx.TargetSymbol))
            .Collect();

        var jsonContext = context.CompilationProvider.Select(static (c, _) => FindJsonContext(c));
        var asmToken = context.CompilationProvider.Select(static (c, _) => AsmToken(c));
        var accountScoped = context.CompilationProvider.Select(static (c, _) => ReadAccountScoped(c));
        var bindings = context.AnalyzerConfigOptionsProvider.Select(static (o, _) => ApiLiteBindings.From(o.GlobalOptions));

        context.RegisterSourceOutput(
            controllers.Combine(jsonContext).Combine(asmToken).Combine(accountScoped).Combine(bindings),
            static (spc, pair) => Emit(
                spc, pair.Left.Left.Left.Left, pair.Left.Left.Left.Right, pair.Left.Left.Right,
                pair.Left.Right, pair.Right));

        var declarations = context.SyntaxProvider
            .ForAttributeWithMetadataName(ApiParams.AttributeName,
                static (n, _) => n is ParameterSyntax,
                static (ctx, _) => ctx.TargetSymbol as IParameterSymbol)
            .Where(static x => x is not null)
            .Combine(bindings)
            .Select(static (pair, _) => CheckUsage(pair.Left, pair.Right))
            .Where(static x => x is not null)
            .Collect();

        context.RegisterSourceOutput(declarations, static (spc, problems) =>
        {
            foreach (var p in problems)
                spc.ReportDiagnostic(Diagnostic.Create(
                    p!.Inert ? InertApiParamAttribute : UnsupportedApiParamConstraint, null, p.Parameter, p.Method, p.Reason));
        });
    }

    internal static string AsmToken(Compilation c)
    {
        var name = c.AssemblyName ?? "App";
        var sb = new StringBuilder();
        foreach (var ch in name) if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        var s = sb.Length == 0 ? "App" : sb.ToString();
        if (char.IsDigit(s[0])) s = "_" + s;
        return char.ToUpperInvariant(s[0]) + s.Substring(1);
    }

    internal static ImmutableArray<string> ReadAccountScoped(Compilation compilation)
    {
        const string metadataKey = "Neemle.Api.Lite.AccountScopedPermissions.v1";
        var carriers = new List<string?>();
        var assemblies = new[] { compilation.Assembly }
            .Concat(compilation.SourceModule.ReferencedAssemblySymbols);
        foreach (var assembly in assemblies)
        foreach (var attribute in assembly.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != "System.Reflection.AssemblyMetadataAttribute"
                || attribute.ConstructorArguments.Length != 2
                || attribute.ConstructorArguments[0].Value as string != metadataKey)
                continue;
            carriers.Add(attribute.ConstructorArguments[1].Value as string);
        }

        if (carriers.Count != 1 || carriers[0] is not { Length: > 0 } manifest)
            return ImmutableArray<string>.Empty;
        var permissions = manifest.Split('\n');
        if (permissions.Any(p => p.Length == 0 || p != p.Trim())
            || permissions.Distinct(System.StringComparer.Ordinal).Count() != permissions.Length)
            return ImmutableArray<string>.Empty;
        return permissions.ToImmutableArray();
    }

    internal static Controller ReadController(INamedTypeSymbol s)
    {
        var ctor = s.InstanceConstructors
            .Where(c => c.DeclaredAccessibility == Accessibility.Public)
            .OrderByDescending(c => c.Parameters.Length)
            .First();
        var deps = ctor.Parameters.Select(p => p.Type.ToDisplayString()).ToImmutableArray();
        var classAuthorize = HasAttr(s, "Neemle.Api.Lite.AuthorizeAttribute");

        var (optIn, globalPrefix, ctrlPrefix) = ReadRoutePrefix(s);
        var skipTenantResolution = HasSkipTenantResolution(s);

        var actions = new List<Action>();
        foreach (var m in s.GetMembers().OfType<IMethodSymbol>())
        {
            foreach (var a in m.GetAttributes())
            {
                var verb = a.AttributeClass?.ToDisplayString() switch
                {
                    "Neemle.Api.Lite.GetAttribute" => "Get",
                    "Neemle.Api.Lite.PostAttribute" => "Post",
                    "Neemle.Api.Lite.PutAttribute" => "Put",
                    "Neemle.Api.Lite.DeleteAttribute" => "Delete",
                    _ => null,
                };
                if (verb is null || a.ConstructorArguments.Length == 0) continue;
                var rawRoute = a.ConstructorArguments[0].Value as string ?? "/";
                var route = optIn ? CombineRoute(globalPrefix, ctrlPrefix, rawRoute) : rawRoute;
                var hasLeadingSlash = optIn && rawRoute.StartsWith("/");
                var tokens = Regex.Matches(route, "{(\\w+)}").Cast<Match>().Select(x => x.Groups[1].Value).ToImmutableHashSet();
                var permission = AttrArg(m, "Neemle.Api.Lite.RequirePermissionAttribute");
                var permissionDenialAudits = m.GetAttributes()
                    .Where(x => x.AttributeClass?.ToDisplayString() == "Neemle.Api.Lite.AuditPermissionDenialAttribute")
                    .Select(x => new PermissionDenialAuditDeclaration(
                        x.ConstructorArguments.Length > 0 ? x.ConstructorArguments[0].Value as string : null,
                        x.ConstructorArguments.Length > 1 ? x.ConstructorArguments[1].Value as string : null,
                        x.NamedArguments.FirstOrDefault(n => n.Key == "EntityIdRouteParameter").Value.Value as string))
                    .ToImmutableArray();
                var hasWorkspaceIdToken = !skipTenantResolution && tokens.Contains("workspaceId");
                var hasProjectIdToken = !skipTenantResolution && tokens.Contains("projectId");
                var requireProjectMutate = HasAttr(m, "Neemle.Api.Lite.RequireProjectMutateAttribute");
                var requireWorkspaceOwner = HasAttr(m, "Neemle.Api.Lite.RequireTenantOwnerAttribute");
                var requireWorkspaceMember = HasAttr(m, "Neemle.Api.Lite.RequireTenantMemberAttribute");
                var workspaceOwnerOrPermission = AttrArg(m, "Neemle.Api.Lite.RequireTenantOwnerOrPermissionAttribute");

                var ps = m.Parameters.Select(p =>
                {
                    var t = p.Type.ToDisplayString();
                    var inert = HasInertParameterValidation(p);
                    var doc = ApiParams.Read(p);
                    if (HasAttr(p, "Neemle.Api.Lite.CurrentUserAttribute")) return new AParam(p.Name, t, "current", null, InertValidation: inert);
                    if (HasAttr(p, "Neemle.Api.Lite.CurrentPatAttribute"))
                        return new AParam(p.Name, t, "pat", null, InertValidation: inert,
                            Nullable: p.Type.IsReferenceType && p.Type.NullableAnnotation == NullableAnnotation.Annotated);
                    if (t == "Microsoft.AspNetCore.Http.HttpContext") return new AParam(p.Name, t, "ctx", null, InertValidation: inert);
                    if (tokens.Contains(p.Name)) return new AParam(p.Name, t, "route", null, InertValidation: inert, Doc: doc);
                    if (QueryTypeOf(p.Type) is { } queryType)
                        return new AParam(p.Name, t, "query", null, QueryType: queryType,
                            QueryRequired: queryType != "multi" && !IsOptionalQuery(p.Type), InertValidation: inert, Doc: doc);
                    var validate = p.Type is INamedTypeSymbol bt && bt.GetMembers().OfType<IPropertySymbol>()
                        .Where(pr => pr.Type.SpecialType == SpecialType.System_String)
                        .Any(pr => pr.GetAttributes().Any(at => at.AttributeClass?.ToDisplayString() is
                            "Neemle.Api.Lite.Validation.RequiredAttribute" or "Neemle.Api.Lite.Validation.MinLengthAttribute"
                            or "Neemle.Api.Lite.Validation.MaxLengthAttribute" or "Neemle.Api.Lite.Validation.EmailAttribute"));
                    return new AParam(p.Name, t, "body", BodyTypeName(p.Type), validate, InertValidation: inert);
                }).ToImmutableArray();

                var authorize = classAuthorize || HasAttr(m, "Neemle.Api.Lite.AuthorizeAttribute")
                    || permission is not null || ps.Any(p => p.Kind == "current");

                actions.Add(new Action(verb, route, rawRoute, hasLeadingSlash, m.Name, authorize, permission,
                    permissionDenialAudits, ps, hasWorkspaceIdToken, hasProjectIdToken, requireProjectMutate,
                    requireWorkspaceOwner, requireWorkspaceMember, OutcomeCarrier(m.ReturnType), OutcomeOkTypeName(m.ReturnType),
                    workspaceOwnerOrPermission));
            }
        }
        return new Controller(s.ContainingNamespace.ToDisplayString(), s.Name, deps, actions.ToImmutableArray());
    }

    private static void Emit(SourceProductionContext spc, ImmutableArray<Controller> controllers,
        string? jsonContext, string asmToken, ImmutableArray<string> accountScopedPermissions, ApiLiteBindings b)
    {
        if (controllers.IsDefaultOrEmpty) return;
        var json = jsonContext is null ? null : $"global::{jsonContext}";

        var actions = new List<object>();
        foreach (var c in controllers)
        {
            var ctorArgs = string.Join(", ", c.CtorDeps.Select(d => $"ctx.RequestServices.GetRequiredService<global::{d}>()"));
            var ctorNew = $"global::{c.Namespace}.{c.Type}({ctorArgs})";
            foreach (var a in c.Actions)
            {
                if (a.HasWorkspaceIdToken && a.HasProjectIdToken)
                    spc.ReportDiagnostic(Diagnostic.Create(BothTenantTokens, null, a.Route));

                if (a.HasLeadingSlash)
                    spc.ReportDiagnostic(Diagnostic.Create(LeadingSlashInActionRoute, null, a.RawRoute));

                var wsHookRan = a.Authorize && a.HasWorkspaceIdToken;
                var pjHookRan = a.Authorize && a.HasProjectIdToken;

                if (a.Permission is { } permission
                    && !accountScopedPermissions.Contains(permission, System.StringComparer.Ordinal)
                    && !wsHookRan && !pjHookRan)
                    spc.ReportDiagnostic(Diagnostic.Create(
                        PermissionWithoutTenant, null, a.Name, a.Route, permission));

                var permissionDenialAudit = ValidatePermissionDenialAudit(spc, a, wsHookRan);

                if (a.RequireProjectMutate && !pjHookRan)
                    spc.ReportDiagnostic(Diagnostic.Create(InertProjectMutateAttribute, null, a.Name, a.Route));

                var requireProjectMutate = a.RequireProjectMutate;

                var workspacePredicateCount = (a.RequireTenantOwner ? 1 : 0) + (a.RequireTenantMember ? 1 : 0)
                    + (a.WorkspaceOwnerOrPermission is not null ? 1 : 0);

                if (workspacePredicateCount > 1)
                    spc.ReportDiagnostic(Diagnostic.Create(BothWorkspacePredicateAttributes, null, a.Name, a.Route));

                if (workspacePredicateCount > 0 && !wsHookRan)
                    spc.ReportDiagnostic(Diagnostic.Create(InertWorkspacePredicateAttribute, null, a.Name, a.Route,
                        a.RequireTenantOwner ? "[RequireTenantOwner]"
                            : a.RequireTenantMember ? "[RequireTenantMember]"
                            : "[RequireTenantOwnerOrPermission]"));

                var requireWorkspaceOwner = a.RequireTenantOwner;
                var requireWorkspaceMember = a.RequireTenantMember;
                var workspaceOwnerOrPermission = a.WorkspaceOwnerOrPermission;

                var outcomeOkTypeName = a.OutcomeCarrier == b.Outcome ? a.OutcomeOkTypeName : null;
                if (outcomeOkTypeName is not null && json is null)
                    spc.ReportDiagnostic(Diagnostic.Create(OutcomeWithoutJsonContext, null, a.Name, a.Route));
                var isOutcome = outcomeOkTypeName is not null && json is not null;

                var callArgs = new List<string>();
                var pms = new List<object>();
                foreach (var p in a.Params)
                {
                    if (p.InertValidation)
                        spc.ReportDiagnostic(Diagnostic.Create(InertParameterValidation, null, p.Name, a.Name, a.Route));

                    var checks = ApiParams.Checks(p.Name, p.Kind, p.QueryType, p.QueryRequired, p.Doc);

                    switch (p.Kind)
                    {
                        case "ctx": callArgs.Add("ctx"); break;
                        case "current": callArgs.Add(p.TypeFull == "System.Guid" ? "global::System.Guid.Parse(__uid)" : "__uid"); break;
                        case "pat":
                        {
                            if (!p.Nullable)
                                spc.ReportDiagnostic(Diagnostic.Create(NonNullableCurrentPat, null, p.Name, a.Name, a.Route));
                            pms.Add(new { IsRoute = false, IsQuery = false, IsQueryRequired = false, IsBodyNoJson = false, IsBodyJson = false, IsPat = true, Validate = false, p.Name, p.TypeFull, BodyTypeName = "", JsonRef = "", RouteExpr = "", QueryExpr = "", QueryUnwrap = "", QueryError = "", Checks = "" });
                            callArgs.Add(p.Name);
                            break;
                        }
                        case "route":
                        {
                            var __re = RouteParamExpr(b, p.Name, p.TypeFull, wsHookRan, pjHookRan);
                            pms.Add(new { IsRoute = true, IsQuery = false, IsQueryRequired = false, IsBodyNoJson = false, IsBodyJson = false, IsPat = false, Validate = false, p.Name, TypeFull = "", BodyTypeName = "", JsonRef = "", RouteExpr = __re, QueryExpr = "", QueryUnwrap = "", QueryError = "", Checks = checks });
                            callArgs.Add(p.Name);
                            break;
                        }
                        case "query":
                        {
                            var qt = p.QueryType!;
                            pms.Add(new { IsRoute = false, IsQuery = true, IsQueryRequired = p.QueryRequired, IsBodyNoJson = false, IsBodyJson = false, IsPat = false, Validate = false, p.Name, TypeFull = "", BodyTypeName = "", JsonRef = "", RouteExpr = "", QueryExpr = QueryParamExpr(p.Name, qt), QueryUnwrap = QueryUnwrap(qt), QueryError = QueryRequiredError(p.Name, qt), Checks = checks });
                            callArgs.Add(p.Name);
                            break;
                        }
                        default:
                            if (json is null)
                            {
                                spc.ReportDiagnostic(Diagnostic.Create(MissingJsonContext, null, p.TypeFull));
                                pms.Add(new { IsRoute = false, IsQuery = false, IsQueryRequired = false, IsBodyNoJson = true, IsBodyJson = false, IsPat = false, Validate = false, p.Name, p.TypeFull, BodyTypeName = "", JsonRef = "", RouteExpr = "", QueryExpr = "", QueryUnwrap = "", QueryError = "", Checks = "" });
                            }
                            else
                            {
                                pms.Add(new { IsRoute = false, IsQuery = false, IsQueryRequired = false, IsBodyNoJson = false, IsBodyJson = true, IsPat = false, p.Validate, p.Name, p.TypeFull, BodyTypeName = p.BodyTypeName ?? "", JsonRef = json, RouteExpr = "", QueryExpr = "", QueryUnwrap = "", QueryError = "", Checks = "" });
                            }
                            callArgs.Add(p.Name);
                            break;
                    }
                }
                actions.Add(new
                {
                    a.Verb,
                    a.Route,
                    a.Name,
                    a.Authorize,
                    HasPermission = a.Permission is not null,
                    Permission = a.Permission ?? "",
                    HasPermissionDenialAudit = permissionDenialAudit is not null,
                    PermissionDenialEntityType = EscapeStringLiteral(permissionDenialAudit?.EntityType ?? ""),
                    PermissionDenialAttempted = EscapeStringLiteral(permissionDenialAudit?.Attempted ?? ""),
                    PermissionDenialEntityId = permissionDenialAudit?.EntityIdRouteParameter is { } entityIdParameter
                        ? RouteParamExpr(b, entityIdParameter, "System.Guid", wsHookRan, pjHookRan)
                        : "global::System.Guid.Empty",
                    CtorNew = ctorNew,
                    Params = pms,
                    CallArgs = string.Join(", ", callArgs),
                    HasWorkspaceIdToken = wsHookRan,
                    HasProjectIdToken = pjHookRan,
                    RequireProjectMutate = requireProjectMutate,
                    RequireTenantOwner = requireWorkspaceOwner,
                    RequireTenantMember = requireWorkspaceMember,
                    RequireTenantOwnerOrPermission = workspaceOwnerOrPermission is not null,
                    TenantOwnerOrPermissionKey = EscapeStringLiteral(workspaceOwnerOrPermission ?? ""),
                    IsOutcome = isOutcome,
                    OkJsonRef = isOutcome ? json! : "",
                    OkTypeName = isOutcome ? outcomeOkTypeName! : "",
                });
            }
        }

        var code = global::Neemle.Api.Lite.Generator.Templating.Template.RenderResource(
            typeof(ApiGenerator).Assembly, "Endpoints.cs-template", new { Actions = actions, AsmToken = asmToken, B = b });
        spc.AddSource("ApiLite.Endpoints.g.cs", code);
    }

    private static string? FindJsonContext(Compilation c)
    {
        var baseType = c.GetTypeByMetadataName("System.Text.Json.Serialization.JsonSerializerContext");
        if (baseType is null) return null;
        string? found = null;
        void Walk(INamespaceSymbol ns)
        {
            foreach (var t in ns.GetTypeMembers())
                if (found is null && Inherits(t, baseType)) found = t.ToDisplayString();
            foreach (var n in ns.GetNamespaceMembers()) Walk(n);
        }
        Walk(c.Assembly.GlobalNamespace);
        return found;
    }

    private static bool Inherits(INamedTypeSymbol t, INamedTypeSymbol b)
    {
        for (var x = t.BaseType; x is not null; x = x.BaseType)
            if (SymbolEqualityComparer.Default.Equals(x, b)) return true;
        return false;
    }

    internal static (bool OptIn, string GlobalPrefix, string CtrlPrefix) ReadRoutePrefix(INamedTypeSymbol s)
    {
        var acAttr = s.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "Neemle.Api.Lite.ApiControllerAttribute");
        var ctrlPrefix = (acAttr is { ConstructorArguments.Length: > 0 } ? acAttr.ConstructorArguments[0].Value as string : null) ?? "";
        var versioned = acAttr is not null && acAttr.NamedArguments.Any(n => n.Key == "Versioned" && n.Value.Value is true);
        var optIn = versioned || ctrlPrefix.Length > 0;
        var globalPrefix = optIn
            ? (s.ContainingAssembly.GetAttributes()
                   .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "Neemle.Api.Lite.ApiRoutePrefixAttribute")
                   is { ConstructorArguments.Length: > 0 } gp ? gp.ConstructorArguments[0].Value as string ?? ApiRoutePrefixDefault.Value : ApiRoutePrefixDefault.Value)
            : "";
        return (optIn, globalPrefix, ctrlPrefix);
    }

    internal static bool HasSkipTenantResolution(INamedTypeSymbol s)
    {
        var acAttr = s.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "Neemle.Api.Lite.ApiControllerAttribute");
        return acAttr is not null && acAttr.NamedArguments.Any(n => n.Key == "SkipTenantResolution" && n.Value.Value is true);
    }

    internal static string CombineRoute(params string[] parts)
    {
        var segs = parts.SelectMany(p => (p ?? "").Split('/')).Where(x => x.Length > 0);
        var joined = string.Join("/", segs);
        return joined.Length == 0 ? "/" : "/" + joined;
    }

    internal static string? OutcomeCarrier(ITypeSymbol returnType) =>
        OutcomeShape(returnType) is { } outcome ? outcome.ConstructedFrom.ToDisplayString() : null;

    internal static string? OutcomeOkTypeName(ITypeSymbol returnType) =>
        OutcomeShape(returnType) is { } outcome ? BodyTypeName(outcome.TypeArguments[0]) : null;

    private static INamedTypeSymbol? OutcomeShape(ITypeSymbol returnType)
    {
        if (returnType is not INamedTypeSymbol { IsGenericType: true } task
            || task.TypeArguments.Length != 1
            || task.ConstructedFrom.ToDisplayString() != "System.Threading.Tasks.Task<TResult>")
            return null;
        if (task.TypeArguments[0] is not INamedTypeSymbol { IsGenericType: true } outcome
            || outcome.TypeArguments.Length != 1)
            return null;
        return outcome;
    }

    internal static string BodyTypeName(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { IsGenericType: true } named
            && named.TypeArguments.Length == 1
            && named.ConstructedFrom.ToDisplayString() == "System.Collections.Generic.List<T>")
        {
            return "List" + named.TypeArguments[0].Name;
        }
        return type.Name;
    }

    internal static string? QueryTypeOf(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { IsGenericType: true } list
            && list.TypeArguments.Length == 1
            && list.ConstructedFrom.ToDisplayString() == "System.Collections.Generic.IReadOnlyList<T>"
            && list.TypeArguments[0].SpecialType == SpecialType.System_String)
            return "multi";

        var t = UnderlyingQueryType(type);
        return t.SpecialType switch
        {
            SpecialType.System_String => "string",
            SpecialType.System_Boolean => "bool",
            SpecialType.System_Int32 => "int",
            SpecialType.System_Int64 => "long",
            SpecialType.System_Double => "double",
            SpecialType.System_Single => "float",
            SpecialType.System_Decimal => "decimal",
            SpecialType.System_DateTime => "datetime",
            _ => t.ToDisplayString() switch
            {
                "System.Guid" => "guid",
                "System.DateOnly" => "dateonly",
                _ => null,
            },
        };
    }

    private static ITypeSymbol UnderlyingQueryType(ITypeSymbol type) =>
        type is INamedTypeSymbol { IsGenericType: true } n
        && n.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T
            ? n.TypeArguments[0]
            : type;

    internal static bool IsOptionalQuery(ITypeSymbol type) =>
        (type is INamedTypeSymbol { IsGenericType: true } n && n.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T)
        || (type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated);

    internal static string QueryParamExpr(string paramName, string queryType)
    {
        const string inv = "global::System.Globalization.CultureInfo.InvariantCulture";
        const string num = "global::System.Globalization.NumberStyles.Integer";
        const string flt = "global::System.Globalization.NumberStyles.Float | global::System.Globalization.NumberStyles.AllowThousands";
        var key = "\"" + paramName + "\"";
        var raw = $"ctx.Request.Query[{key}].ToString()";
        var v = "__qv_" + paramName;
        string Parse(string type, string extra) => $"global::{type}.TryParse({raw}, {extra}out var {v}) ? {v} : (global::{type}?)null";

        return queryType switch
        {
            "multi" => $"global::System.Linq.Enumerable.ToList(global::System.Linq.Enumerable.Select(ctx.Request.Query[{key}], static __qs => __qs ?? \"\"))",
            "string" => $"ctx.Request.Query.TryGetValue({key}, out var {v}) ? {v}.ToString() : null",
            "guid" => Parse("System.Guid", ""),
            "bool" => Parse("System.Boolean", ""),
            "int" => Parse("System.Int32", $"{num}, {inv}, "),
            "long" => Parse("System.Int64", $"{num}, {inv}, "),
            "double" => Parse("System.Double", $"{flt}, {inv}, "),
            "float" => Parse("System.Single", $"{flt}, {inv}, "),
            "decimal" => Parse("System.Decimal", $"{flt}, {inv}, "),
            "datetime" => Parse("System.DateTime", $"{inv}, global::System.Globalization.DateTimeStyles.RoundtripKind, "),
            "dateonly" => Parse("System.DateOnly", $"{inv}, global::System.Globalization.DateTimeStyles.None, "),
            _ => raw,
        };
    }

    internal static string QueryUnwrap(string queryType) => queryType is "string" or "multi" ? "" : ".Value";

    internal static string QueryRequiredError(string paramName, string queryType) =>
        queryType == "string"
            ? $"query parameter '{paramName}' is required"
            : $"query parameter '{paramName}' is required and must be a valid {queryType}";

    private static ApiParamProblem? CheckUsage(IParameterSymbol? p, ApiLiteBindings b)
    {
        if (p is null) return null;
        var doc = ApiParams.Read(p);
        if (doc is null) return null;

        if (p.ContainingSymbol is not IMethodSymbol m)
            return Inert(p.Name, "?", "it is not a parameter of a method");

        var name = p.Name;
        var method = m.Name;
        var type = m.ContainingType;

        if (type is null || !HasAttr(type, "Neemle.Api.Lite.ApiControllerAttribute"))
            return Inert(name, method,
                "the declaring type carries no [ApiController], so no REST generator ever reads this method "
                + "and neither the OpenAPI document nor any runtime check would exist");

        var verb = m.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() is
            "Neemle.Api.Lite.GetAttribute" or "Neemle.Api.Lite.PostAttribute" or "Neemle.Api.Lite.PutAttribute" or "Neemle.Api.Lite.DeleteAttribute");
        var published = verb is { ConstructorArguments.Length: > 0 };

        var mcp = m.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == McpToolGenerator.ToolAttribute);
        if (!published && !mcp)
            return Inert(name, method,
                "the method carries no [Get]/[Post]/[Put]/[Delete] route attribute and no [McpTool], so it is "
                + "not a published action and has no parameters to describe");

        if (HasAttr(p, "Neemle.Api.Lite.CurrentUserAttribute"))
            return Inert(name, method,
                "a [CurrentUser] parameter is supplied by the authenticator from the caller's token, never "
                + "sent by the caller, so no surface publishes it and no check would be reachable");

        if (HasAttr(p, "Neemle.Api.Lite.CurrentPatAttribute"))
            return Inert(name, method,
                "a [CurrentPat] parameter is the token that authenticated the call — the MCP wrapper hands it "
                + "over and the REST pipeline has none to hand — so it is never an argument a caller sends, and "
                + "neither surface publishes it");

        if (p.Type.ToDisplayString() == "Microsoft.AspNetCore.Http.HttpContext")
            return Inert(name, method,
                "an HttpContext parameter is the request itself, not a value a caller supplies");

        var (optIn, globalPrefix, ctrlPrefix) = ReadRoutePrefix(type);
        var rawRoute = published ? verb!.ConstructorArguments[0].Value as string ?? "/" : "";
        var route = optIn && published ? CombineRoute(globalPrefix, ctrlPrefix, rawRoute) : rawRoute;
        var tokens = Regex.Matches(route, "{(\\w+)}").Cast<Match>().Select(x => x.Groups[1].Value).ToImmutableHashSet();

        string kind;
        string? queryType = null;
        if (tokens.Contains(name)) kind = "route";
        else if (QueryTypeOf(p.Type) is { } qt) { kind = "query"; queryType = qt; }
        else if (!published && new McpToolGenerator(b).BindsOneArgument(p.Type)) kind = "mcp";
        else
            return Inert(name, method,
                published
                    ? "the parameter binds from the REQUEST BODY, and a body is described by its DTO's own "
                      + "properties — put the documentation there, where the schema generator reads it"
                    : "the parameter is a body shape, which the MCP wrapper binds member by member — this "
                      + "declaration describes the shape rather than any argument a caller sends, so no "
                      + "surface would publish it");

        if (!published && doc.HasCheckedConstraint)
            return new ApiParamProblem(name, method,
                "the method carries [McpTool] but no [Get]/[Post]/[Put]/[Delete], so it has no REST binding "
                + "site and no generated check runs for it. A constraint declared here would be published "
                + "into the MCP inputSchema and verified by nothing. Describe the parameter, and let the "
                + "action's own reader refuse the values it knows about",
                Inert: false);

        if (!published && doc.ValuesFrom is not null && !doc.RendersVocabulary)
            return new ApiParamProblem(name, method,
                "the method carries [McpTool] but no [Get]/[Post]/[Put]/[Delete], and an MCP argument is "
                + "published as a type and a DESCRIPTION and nothing else — there is no enum keyword in the "
                + "inputSchema for a vocabulary to land in. So a ValuesFrom this description does not render "
                + "names a set no caller is ever shown and no generated check reads. Write '{"
                + ApiParams.VocabularyPlaceholder + "}' into the description, which is the one channel MCP "
                + "has for it, or drop the key",
                Inert: false);

        var violation = ApiParams.Violation(
            doc,
            ApiParams.CapacityOf(kind, queryType, p.Type.ToDisplayString()),
            bindsMultiple: kind == "query" && queryType == "multi");
        return violation is null ? null : new ApiParamProblem(name, method, violation, Inert: false);
    }

    private static ApiParamProblem Inert(string parameter, string method, string reason) =>
        new(parameter, method, reason, Inert: true);

    private static bool HasInertParameterValidation(IParameterSymbol p) =>
        p.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is
            "Neemle.Api.Lite.Validation.RequiredAttribute" or "Neemle.Api.Lite.Validation.MinLengthAttribute"
            or "Neemle.Api.Lite.Validation.MaxLengthAttribute" or "Neemle.Api.Lite.Validation.EmailAttribute");

    internal static string RouteParamExpr(ApiLiteBindings b, string paramName, string typeFull, bool wsHookRan, bool pjHookRan)
    {
        if (typeFull == "System.Guid" && paramName == "workspaceId" && wsHookRan)
            return $"global::{b.RequestFacts}.Of(ctx).TenantId!.Value";
        if (typeFull == "System.Guid" && paramName == "projectId" && pjHookRan)
            return $"global::{b.RequestFacts}.Of(ctx).ProjectId!.Value";
        var rv = $"ctx.Request.RouteValues[\"{paramName}\"]?.ToString() ?? \"\"";
        if (typeFull == "System.Guid") return $"global::System.Guid.Parse({rv})";
        if (typeFull == "System.Guid?")
        {
            var v = "__rt_" + paramName;
            return $"global::System.Guid.TryParse({rv}, out var {v}) ? {v} : (global::System.Guid?)null";
        }
        return rv;
    }

    private static bool HasAttr(ISymbol s, string name) =>
        s.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == name);

    private static string? AttrArg(ISymbol s, string name)
    {
        var a = s.GetAttributes().FirstOrDefault(x => x.AttributeClass?.ToDisplayString() == name);
        return a is { ConstructorArguments.Length: > 0 } ? a.ConstructorArguments[0].Value as string : null;
    }

    private static PermissionDenialAuditDeclaration? ValidatePermissionDenialAudit(
        SourceProductionContext spc, Action action, bool workspaceHookRan)
    {
        if (action.PermissionDenialAudits.IsDefaultOrEmpty) return null;

        string? reason = null;
        if (action.PermissionDenialAudits.Length != 1)
            reason = "exactly one [AuditPermissionDenial] declaration is allowed";

        var declaration = action.PermissionDenialAudits[0];
        if (reason is null && (action.Permission is null || !workspaceHookRan))
            reason = "the declaration requires [RequirePermission] and a generated literal {workspaceId} tenant hook";
        if (reason is null && (string.IsNullOrWhiteSpace(declaration.EntityType)
                               || string.IsNullOrWhiteSpace(declaration.Attempted)))
            reason = "entityType and attempted must be non-blank compile-time strings";

        if (reason is null && declaration.EntityIdRouteParameter is { } entityIdParameter)
        {
            if (string.IsNullOrWhiteSpace(entityIdParameter))
                reason = "EntityIdRouteParameter must be omitted or name one Guid route parameter";
            else
            {
                var routeTokenCount = Regex.Matches(action.Route, "{(\\w+)}").Cast<Match>()
                    .Count(m => m.Groups[1].Value == entityIdParameter);
                var routeParameters = action.Params
                    .Where(p => p.Name == entityIdParameter && p.Kind == "route" && p.TypeFull == "System.Guid")
                    .ToArray();
                if (routeTokenCount != 1 || routeParameters.Length != 1)
                    reason = $"EntityIdRouteParameter '{entityIdParameter}' must name exactly one Guid route parameter and route token";
            }
        }

        if (reason is null) return declaration;
        spc.ReportDiagnostic(Diagnostic.Create(InvalidPermissionDenialAudit, null, action.Name, action.Route, reason));
        return null;
    }

    private static string EscapeStringLiteral(string value) =>
        value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static readonly DiagnosticDescriptor MissingJsonContext = new(
        "APILITE001", "No JsonSerializerContext found",
        "A request body of type '{0}' needs a JsonSerializerContext for AOT-safe deserialization",
        "ApiLite", DiagnosticSeverity.Warning, true);

    private static readonly DiagnosticDescriptor OutcomeWithoutJsonContext = new(
        "APILITE005", "An Outcome-returning action needs a JsonSerializerContext",
        "Action '{0}' (route '{1}') returns Task<Outcome<T>>, so the generator must serialize T on the OK " +
        "path, but this assembly declares no JsonSerializerContext — the action would silently fall back " +
        "to the Task<IResult> shape and fail to compile. Add a JsonSerializerContext, or return " +
        "Task<IResult> and call ApiHelpers.ToResult in the action body.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor BothTenantTokens = new(
        "APILITE002", "Route declares both workspaceId and projectId route tokens",
        "Route '{0}' declares both {{workspaceId}} and {{projectId}} tokens; the generated tenant-" +
        "resolution hook assumes exactly one or neither — add an explicit reconciliation branch " +
        "before a route may declare both",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InertProjectMutateAttribute = new(
        "APILITE004", "[RequireProjectMutate] cannot take effect on this action",
        "Action '{0}' (route '{1}') carries [RequireProjectMutate] but the generated {{projectId}} " +
        "tenant-resolution hook does not run for it — the combined route declares no literal " +
        "{{projectId}} token, or the controller sets [ApiController(SkipTenantResolution = true)], or the " +
        "action is not authenticated (no [Authorize], no [RequirePermission], no [CurrentUser] parameter) " +
        "— so NO gate is emitted at all, while guardrail-tenant-scope.cs matches the attribute's text and " +
        "reports the endpoint as gated",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InertWorkspacePredicateAttribute = new(
        "APILITE020",
        "[RequireTenantOwner]/[RequireTenantMember]/[RequireTenantOwnerOrPermission] cannot take effect on this action",
        "Action '{0}' (route '{1}') carries {2} but the generated {{workspaceId}} " +
        "tenant-resolution hook does not run for it — the combined route declares no literal " +
        "{{workspaceId}} token, or the controller sets [ApiController(SkipTenantResolution = true)], or the " +
        "action is not authenticated (no [Authorize], no [RequirePermission], no [CurrentUser] parameter) " +
        "— so NO gate is emitted at all, while guardrail-tenant-scope.cs matches the attribute's text and " +
        "reports the endpoint as gated. This is the same class of failure as APILITE004 for [RequireProjectMutate].",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor BothWorkspacePredicateAttributes = new(
        "APILITE021", "An action cannot carry more than one workspace-predicate attribute",
        "Action '{0}' (route '{1}') carries more than one of [RequireTenantOwner], [RequireTenantMember] " +
        "and [RequireTenantOwnerOrPermission]. Exactly one predicate substitutes for the generated " +
        "{{workspaceId}} hook's default CanAccessTenant check, never a composition of two or three — pick " +
        "the one predicate this action actually needs. [RequireTenantOwnerOrPermission] already expresses " +
        "an owner-OR-permission disjunction inside its own single substituted predicate; it is not a second " +
        "arm to combine with the other two.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor NonNullableCurrentPat = new(
        "APILITE016", "A [CurrentPat] parameter of a REST-published action must be nullable",
        "Parameter '{0}' of action '{1}' (route '{2}') carries [CurrentPat] and is not a nullable reference " +
        "type. The MCP wrapper hands this parameter the token that authenticated the call, but this action " +
        "also carries a verb, and the REST pipeline authenticates with a JWT — there is no token on that " +
        "path and the generator binds null. Declaring it non-nullable would state that a token is always " +
        "present, which is false for every REST call, and the action would dereference it. Declare it " +
        "nullable and decide in the action what an absent token means — it is the fact that separates an " +
        "agent's call over MCP from a person's over REST.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InertParameterValidation = new(
        "APILITE006", "A Neemle.Api.Lite.Validation attribute on an action parameter does nothing",
        "Parameter '{0}' of action '{1}' (route '{2}') carries a Neemle.Api.Lite.Validation attribute " +
        "([Required]/[MinLength]/[MaxLength]/[Email]). Those attributes declare " +
        "AttributeTargets.Parameter, so this COMPILES — but ValidationGenerator only ever iterates " +
        "IPropertySymbol, so no rule is generated and nothing is ever checked at runtime. The attribute " +
        "reads as a guarantee and is a no-op, which is worse than its absence. Move the value into a body " +
        "DTO and put the attribute on the PROPERTY, where the generator reads it, or drop the attribute " +
        "and validate in the action body. This is the same class of failure as APILITE004: an attribute " +
        "whose text promises a check that no emitted code performs.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InertApiParamAttribute = new(
        "APILITE011", "[ApiParam] cannot be read here",
        "Parameter '{0}' of method '{1}' carries [ApiParam], but {2}. The attribute would compile and do " +
        "nothing — publishing no description and enforcing no constraint — which is the same silent no-op " +
        "APILITE006 exists to prevent for Neemle.Api.Lite.Validation's parameter-targeted attributes. Move the " +
        "declaration to a route or query parameter of a verb-attributed action on an [ApiController] type, " +
        "or remove it.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor UnsupportedApiParamConstraint = new(
        "APILITE012", "[ApiParam] declares something this parameter cannot carry",
        "Parameter '{0}' of method '{1}' carries an [ApiParam] declaration that cannot be honoured as " +
        "written: {2}. Every constraint on [ApiParam] is enforced by a generated check, so one the " +
        "generator cannot emit is refused here rather than published as though a caller's value were " +
        "being verified.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor LeadingSlashInActionRoute = new(
        "APILITE003", "Opted-in action route begins with a leading slash",
        "Action route '{0}' begins with '/'; when the controller opts into the route-prefix model " +
        "this leading slash is silently absorbed into the combined path — remove it if the " +
        "route is meant to be relative to the controller/global prefix, or drop the route-prefix opt-in " +
        "([ApiController] with no Prefix/Versioned) if an absolute path is intended",
        "ApiLite", DiagnosticSeverity.Warning, true);

    private static readonly DiagnosticDescriptor InvalidPermissionDenialAudit = new(
        "APILITE018", "[AuditPermissionDenial] cannot be emitted safely",
        "Action '{0}' (route '{1}') carries an invalid permission-denial audit declaration: {2}. The audit " +
        "is part of the generated permission-denial branch, so an ambiguous or provenance-free declaration " +
        "is refused instead of compiling without the promised audit.",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor PermissionWithoutTenant = new(
        "APILITE019", "A tenant-scoped permission has no authenticated tenant hook",
        "Action '{0}' (route '{1}') requires permission '{2}', but neither the authenticated workspace nor " +
        "project tenant-resolution hook runs. The permission is treated as tenant-scoped, so the runtime " +
        "authorizer would always deny it without a validated workspace.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal sealed record Controller(string Namespace, string Type, ImmutableArray<string> CtorDeps, ImmutableArray<Action> Actions);
    internal sealed record Action(string Verb, string Route, string RawRoute, bool HasLeadingSlash, string Name,
        bool Authorize, string? Permission, ImmutableArray<PermissionDenialAuditDeclaration> PermissionDenialAudits,
        ImmutableArray<AParam> Params, bool HasWorkspaceIdToken, bool HasProjectIdToken,
        bool RequireProjectMutate = false, bool RequireTenantOwner = false, bool RequireTenantMember = false,
        string? OutcomeCarrier = null, string? OutcomeOkTypeName = null, string? WorkspaceOwnerOrPermission = null);
    internal sealed record PermissionDenialAuditDeclaration(
        string? EntityType, string? Attempted, string? EntityIdRouteParameter);
    internal sealed record AParam(string Name, string TypeFull, string Kind, string? BodyTypeName, bool Validate = false,
        string? QueryType = null, bool QueryRequired = false, bool InertValidation = false, ApiParamDoc? Doc = null,
        bool Nullable = false);

    internal sealed record ApiParamProblem(string Parameter, string Method, string Reason, bool Inert);
}
