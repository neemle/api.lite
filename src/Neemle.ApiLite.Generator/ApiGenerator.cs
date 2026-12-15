using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

[Generator]
public sealed class ApiGenerator : IIncrementalGenerator
{
    // The names of the steps that read a controller and an [ApiParam] declaration: tracked so a test can see what they
    // hold.
    internal const string ReadStep = "ApiLiteApiRead";
    internal const string ParameterStep = "ApiLiteApiParameterRead";
    internal const string ToolParameterStep = "ApiLiteApiToolParameterRead";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var standDown = context.Flag();
        var bindings = context.AnalyzerConfigOptionsProvider.Select(static (o, _) => ApiLiteBindings.From(o.GlobalOptions));
        var declarations = ApiPipeline.EffectiveDeclarations(context, standDown, bindings);
        DeclarationDiagnostics.Register(context, standDown);
        var read = ApiPipeline.ReadControllers(context, standDown, declarations);
        ApiPipeline.ReportUncheckedBodies(context, read);
        ApiPipeline.ReportUnconstructible(context, read);
        ApiPipeline.EmitControllers(context, standDown, bindings, declarations, ApiPipeline.Buildable(read));
        ReportParameterProblems(context, standDown, bindings);
        InertToolParameters.Register(context, standDown);
    }

    private static void ReportParameterProblems(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown,
        IncrementalValueProvider<ApiLiteBindings> bindings)
    {
        var declarations = context.SyntaxProvider
            .ForAttributeWithMetadataName(ApiParams.AttributeName,
                static (n, _) => n is ParameterSyntax,
                static (ctx, _) => (ParameterSyntax)ctx.TargetNode)
            .Combine(bindings)
            .ReadNodesUnlessStoodDown(standDown, context.CompilationProvider, static (c, node, cancellation) =>
                CheckParameter(c, node, cancellation))
            .WithTrackingName(ParameterStep)
            .Where(static x => x is not null)
            .Collect();

        context.RegisterApiLiteOutput(declarations, static (spc, problems) =>
        {
            foreach (var p in problems)
                spc.ReportDiagnostic(Diagnostic.Create(
                    p!.Inert ? InertApiParamAttribute : UnsupportedApiParamConstraint, null, p.Parameter, p.Method, p.Reason));
        });
    }

    internal static string AsmToken(Compilation c)
    {
        var name = c.AssemblyName ?? "App";
        var letters = new string(name.Where(char.IsLetterOrDigit).ToArray());
        var s = letters.Length == 0 ? "App" : letters;
        if (char.IsDigit(s[0])) s = "_" + s;
        return char.ToUpperInvariant(s[0]) + s.Substring(1);
    }

    internal static ImmutableArray<string> ReadTenantFreePermissions(Compilation compilation)
    {
        const string metadataKey = "Neemle.ApiLite.ModelFreePermissions.v1";
        var carriers = new List<string?>();
        var assemblies = new[] { compilation.Assembly }
            .Concat(compilation.SourceModule.ReferencedAssemblySymbols);
        foreach (var assembly in assemblies)
        foreach (var attribute in assembly.GetAttributes())
        {
            if (attribute.ClassName() != "System.Reflection.AssemblyMetadataAttribute"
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

    // The constructor the generated endpoints call: the public one with the most parameters, none for a controller
    // that cannot be built (APILITE050).
    internal static IMethodSymbol? PublicConstructor(INamedTypeSymbol s) =>
        s.InstanceConstructors
            .Where(c => c.DeclaredAccessibility == Accessibility.Public)
            .OrderByDescending(c => c.Parameters.Length)
            .FirstOrDefault();

    // Callers read only a controller PublicConstructor finds one for.
    internal static Controller ReadController(INamedTypeSymbol s) =>
        ReadController(s, LegacyDeclarations.Of(ApiLiteBindings.Default));

    internal static Controller ReadController(INamedTypeSymbol s, ModelDeclarations declarations)
    {
        var ctor = PublicConstructor(s)!;
        var deps = ctor.Parameters.Select(p => p.Type.ToDisplayString()).ToImmutableArray();

        var optIn = ReadRoutePrefix(s).OptIn;

        var actions = new List<Action>();
        foreach (var (m, verb, rawRoute, route, tokens) in VerbActions(s))
        {
            var hasLeadingSlash = optIn && rawRoute.StartsWith("/");
            var security = ActionSecurity.Of(m, declarations, tokens);
            var permission = security.Permission;
            var permissionDenialAudits = security.DenialAudits;

            var ps = m.Parameters.Select(p =>
            {
                var t = p.Type.ToDisplayString();
                var inert = InertToolParameters.IsInert(p);
                var doc = ApiParams.Read(p);
                // The role is what ParameterRoles says: the one classification the OpenAPI generator, the parameter
                // documentation check and JsonRoots (so the body graph) read too.
                var role = ParameterRoles.Of(p, tokens);
                if (role == ParameterRole.Body)
                {
                    // A nullable struct body (Payload?) is validated as its underlying type, through .Value after
                    // the null check.
                    var underlying = NullableUnderlying(p.Type);
                    // The controller is declared in this compilation, so its assembly is the compilation's assembly.
                    var validate = (underlying ?? p.Type) is INamedTypeSymbol bt
                        && ValidationGenerator.HasValidator(bt, s.ContainingAssembly);
                    return new AParam(p.Name, t, "body", BodyTypeName(p.Type), validate, InertValidation: inert,
                        Maps: MapValueChecks(p.Type), ValidateUnderlying: validate && underlying is not null);
                }
                if (role == ParameterRole.Current)
                    return new AParam(p.Name, t, "current", null, InertValidation: inert);
                if (role == ParameterRole.Pat)
                    return new AParam(p.Name, t, "pat", null, InertValidation: inert,
                        Nullable: p.Type.IsReferenceType && p.Type.NullableAnnotation == NullableAnnotation.Annotated);
                if (role == ParameterRole.Context) return new AParam(p.Name, t, "ctx", null, InertValidation: inert);
                if (role == ParameterRole.Token) return new AParam(p.Name, t, "abort", null, InertValidation: inert);
                if (role == ParameterRole.Route)
                    return new AParam(p.Name, t, "route", null, InertValidation: inert, Doc: doc,
                        ModelToken: ModelBinding.Of(declarations, security.ModelTokens, p));
                // Not a body, [CurrentUser], [CurrentPat], HttpContext or route token: only a query is left.
                var queryType = QueryTypeOf(p.Type)!;
                return new AParam(p.Name, t, "query", null, QueryType: queryType,
                    QueryRequired: queryType != "multi" && !IsOptionalQuery(p.Type), InertValidation: inert, Doc: doc);
            }).ToImmutableArray();

            actions.Add(new Action(verb, route, rawRoute, hasLeadingSlash, m.Name, security.Authorize, permission,
                permissionDenialAudits, ps, false, false, OutcomeCarrier(m.ReturnType),
                OutcomeOkTypeName(m.ReturnType), security.ModelTokens, security.Gates, security.SkipResourceGates,
                OutcomeShape(m.ReturnType)?.TypeArguments[0].ToDisplayString(), OutcomeCarriesOkStatus(m.ReturnType),
                declarations.Models.Any(x => x.Parent is null && security.ModelTokens.Contains(x.Token))));
        }
        return new Controller(s.ContainingNamespace.DeclaredName(), s.Name, deps, actions.ToImmutableArray());
    }

    // The T of a Nullable<T> body (a struct body written Payload?), else null.
    private static ITypeSymbol? NullableUnderlying(ITypeSymbol type) =>
        type is INamedTypeSymbol wrapped && wrapped.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? wrapped.TypeArguments[0]
            : null;

    // A REST body parameter whose type carries Neemle.ApiLite.Validation rules that no generated validator checks.
    internal sealed record UncheckedBody(
        Location Where, string Parameter, string Action, string Route, string Type, string Reason);

    // A controller no public constructor of which exists: it is read into no endpoint model, and the class is reported.
    internal sealed record UnconstructibleController(Location Where, string Type);

    internal sealed record ControllerRead(
        Controller? Controller, EquatableArray<UncheckedBody> UncheckedBodies,
        UnconstructibleController? Unconstructible = null);

    internal static ControllerRead ReadControllerAndUncheckedBodies(
        INamedTypeSymbol s, ModelDeclarations declarations, WireIgnore codec)
    {
        if (PublicConstructor(s) is null)
            return new ControllerRead(
                null, ImmutableArray<UncheckedBody>.Empty,
                // A controller is read from its declaration, so it has a source location.
                new UnconstructibleController(s.Locations[0], s.ToDisplayString()));
        var controller = ReadController(s, declarations);
        var found = ImmutableArray.CreateBuilder<UncheckedBody>();
        // ReadController adds one action per VerbActions entry and one AParam per parameter, in order: the body
        // classification is the one it made, not a second test.
        var verbActions = VerbActions(s).ToList();
        var reported = new HashSet<(IParameterSymbol, string)>();
        for (var i = 0; i < verbActions.Count; i++)
        {
            var parameters = verbActions[i].Method.Parameters;
            var action = controller.Actions[i];
            for (var j = 0; j < parameters.Length; j++)
            {
                var read = action.Params[j];
                if (read.Kind != "body" || read.Validate) continue;
                var parameter = parameters[j];
                if ((NullableUnderlying(parameter.Type) ?? parameter.Type) is not INamedTypeSymbol bodyType) continue;
                // One report per parameter and route: a second verb on the same route says nothing new.
                if (reported.Add((parameter, action.Route))
                    && ValidationGenerator.HasRules(bodyType, codec)
                    && ValidationGenerator.NoValidatorReason(bodyType, s.ContainingAssembly) is { } reason)
                    // A parameter of a method declared in source has a location.
                    found.Add(new UncheckedBody(parameter.Locations[0],
                        read.Name, action.Name, action.Route, read.TypeFull, reason));
            }
        }
        return new ControllerRead(controller, found.ToImmutable());
    }

    // Every action of a controller: the method, its verb, the route as written, the combined route and its tokens.
    internal static IEnumerable<(IMethodSymbol Method, string Verb, string RawRoute, string Route, ImmutableHashSet<string> Tokens)> VerbActions(INamedTypeSymbol s)
    {
        var (optIn, globalPrefix, ctrlPrefix) = ReadRoutePrefix(s);
        foreach (var m in s.GetMembers().OfType<IMethodSymbol>())
        foreach (var a in m.GetAttributes())
        {
            var verb = a.ClassName() switch
            {
                "Neemle.ApiLite.GetAttribute" => "Get",
                "Neemle.ApiLite.PostAttribute" => "Post",
                "Neemle.ApiLite.PutAttribute" => "Put",
                "Neemle.ApiLite.DeleteAttribute" => "Delete",
                _ => null,
            };
            if (verb is null || a.ConstructorArguments.Length == 0) continue;
            var rawRoute = a.ConstructorArguments[0].Value as string ?? "/";
            var route = optIn ? CombineRoute(globalPrefix, ctrlPrefix, rawRoute) : rawRoute;
            var tokens = RouteTokenReader.Names(route).ToImmutableHashSet(System.StringComparer.OrdinalIgnoreCase);
            yield return (m, verb, rawRoute, route, tokens);
        }
    }

    // The parameter is bound from the JSON request body: the classification ReadController ends in "body".
    internal static bool IsBodyParameter(IParameterSymbol p, ImmutableHashSet<string> tokens) =>
        ParameterRoles.Of(p, tokens) == ParameterRole.Body;

    // The types the JSON codecs of a controller must cover: each request body and the T of each Task<Outcome<T>> whose
    // carrier is the bound Outcome type.
    internal static IEnumerable<ITypeSymbol> JsonRoots(INamedTypeSymbol controller, ApiLiteBindings b)
    {
        foreach (var (m, _, _, _, tokens) in VerbActions(controller))
        {
            foreach (var p in m.Parameters)
                if (IsBodyParameter(p, tokens)) yield return p.Type;
            if (OutcomeShape(m.ReturnType) is { } outcome && outcome.ConstructedFrom.ToDisplayString() == b.Outcome)
                yield return outcome.TypeArguments[0];
        }
    }

    internal static void Emit(SourceProductionContext spc, ImmutableArray<Controller> controllers,
        string? jsonContext, string asmToken, ImmutableArray<string> modelFreePermissions, ApiLiteBindings b,
        ModelDeclarations declarations)
    {
        if (controllers.IsDefaultOrEmpty) return;
        var json = b.UsesJsonLite ? null : jsonContext;

        var actions = new List<EndpointAction>();
        foreach (var c in controllers)
        {
            foreach (var declared in c.Actions)
            {
                var a = declared.Resolve(b);
                GateDiagnostics.Report(spc, a, modelFreePermissions, declarations);
                var plan = ModelHooks.Plan(a, declarations);

                if (a.HasLeadingSlash)
                    spc.ReportDiagnostic(Diagnostic.Create(LeadingSlashInActionRoute, null, a.RawRoute));

                var tenantHookRan = a.Authorize && a.HasTenantToken && !ModelHooks.Hooks(plan, b.TenantRouteToken);
                var scopeHookRan = a.Authorize && a.HasScopeToken && !ModelHooks.Hooks(plan, b.ScopeRouteToken);

                var permissionDenialAudit = ValidatePermissionDenialAudit(
                    spc, a, plan, a.RootModelHookRuns && (a.HasTenantToken || !a.HasScopeToken));

                var requireScopeMutate = LegacyDeclarations.ScopeMutate(a.Gates);
                var requireTenantOwner = LegacyDeclarations.Owner(a.Gates);
                var requireTenantMember = LegacyDeclarations.Member(a.Gates);
                var tenantOwnerOrPermission = LegacyDeclarations.OwnerOrPermission(a.Gates);

                var outcomeOkTypeName = a.OutcomeCarrier == b.Outcome ? a.OutcomeOkTypeName : null;
                if (outcomeOkTypeName is not null && json is null && !b.UsesJsonLite)
                    spc.ReportDiagnostic(Diagnostic.Create(OutcomeWithoutJsonContext, null, a.Name, a.Route));
                var isOutcome = outcomeOkTypeName is not null && (json is not null || b.UsesJsonLite);

                var callArgs = new List<CsExpression>();
                var bindings = new List<CsStatement>();
                foreach (var p in a.Params)
                {
                    if (p.InertValidation)
                        spc.ReportDiagnostic(Diagnostic.Create(InertParameterValidation, null, p.Name, a.Name, a.Route));

                    var checks = EndpointEmit.Checks(p.Name, p.Kind, p.QueryType, p.QueryRequired, p.Doc);

                    switch (p.Kind)
                    {
                        case "ctx": callArgs.Add(Cs.Id("ctx")); continue;
                        case "abort": callArgs.Add(Cs.Id("ctx").Member("RequestAborted")); continue;
                        case "current":
                            callArgs.Add(p.TypeFull == "System.Guid"
                                ? EndpointEmit.GlobalTypeReference("System.Guid").Member("Parse").Call(Cs.Id("__uid"))
                                : Cs.Id("__uid"));
                            continue;
                        case "pat":
                            if (!p.Nullable)
                                spc.ReportDiagnostic(Diagnostic.Create(NonNullableCurrentPat, null, p.Name, a.Name, a.Route));
                            bindings.Add(EndpointEmit.Unbound(p.TypeFull, p.Name));
                            break;
                        case "route":
                            bindings.Add(EndpointEmit.Route(p.Name,
                                plan is not null && p.ModelToken is not null && ModelHooks.Hooks(plan, p.ModelToken)
                                    ? EndpointEmit.HookId(plan)
                                    : RouteParamExpr(
                                        b, p.Name, p.TypeFull, tenantHookRan && p.ModelToken is not null,
                                        scopeHookRan && p.ModelToken is not null)));
                            bindings.AddRange(checks);
                            break;
                        case "query":
                            bindings.AddRange(EndpointEmit.Query(p.Name, p.QueryType!, p.QueryRequired));
                            bindings.AddRange(checks);
                            break;
                        default:
                            if (json is null && !b.UsesJsonLite)
                            {
                                spc.ReportDiagnostic(Diagnostic.Create(MissingJsonContext, null, p.TypeFull));
                                bindings.Add(EndpointEmit.Unbound(p.TypeFull, p.Name));
                            }
                            else
                            {
                                bindings.AddRange(EndpointEmit.JsonBody(
                                    p.TypeFull, p.Name, json, p.BodyTypeName!, p.Validate, b.McpArgumentValidation,
                                    p.Maps, p.ValidateUnderlying));
                            }
                            break;
                    }
                    callArgs.Add(Cs.Id(p.Name));
                }

                actions.Add(new EndpointAction(
                    a.Verb,
                    a.Route,
                    a.Name,
                    a.Authorize,
                    tenantHookRan,
                    scopeHookRan,
                    requireTenantOwner,
                    requireTenantMember,
                    tenantOwnerOrPermission,
                    requireScopeMutate,
                    a.Permission,
                    permissionDenialAudit is null
                        ? null
                        : new EndpointDenialAudit(
                            permissionDenialAudit.EntityType!,
                            permissionDenialAudit.Attempted!,
                            permissionDenialAudit.EntityIdRouteParameter is { } entityIdParameter
                                ? plan is not null && ModelHooks.IsGuid(plan.Own.IdType) && ModelHooks.Hooks(plan, entityIdParameter)
                                    ? EndpointEmit.HookId(plan)
                                    : RouteParamExpr(b, entityIdParameter, "System.Guid", tenantHookRan, scopeHookRan)
                                : EndpointEmit.GlobalTypeReference("System.Guid").Member("Empty")),
                    SymbolNames.Qualified(c.Namespace, c.Type),
                    c.CtorDeps,
                    bindings,
                    callArgs,
                    isOutcome ? json : null,
                    isOutcome ? outcomeOkTypeName : null,
                    isOutcome && b.UsesJsonLite ? a.OutcomeOkTypeFull : null,
                    isOutcome && a.OutcomeOkStatus,
                    plan,
                    plan is null && !tenantHookRan && !scopeHookRan && !declarations.Bridged
                        && declarations.Facts is not null));
            }
        }

        spc.AddSource("ApiLite.Endpoints.g.cs", EndpointEmit.Render(asmToken, b, actions));
    }

    internal static string? FindJsonContext(Compilation c)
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
        var acAttr = s.GetAttributes().FirstOrDefault(a => a.ClassName() == "Neemle.ApiLite.ApiControllerAttribute");
        var ctrlPrefix = (acAttr is { ConstructorArguments.Length: > 0 } ? acAttr.ConstructorArguments[0].Value as string : null) ?? "";
        var versioned = acAttr is not null && acAttr.NamedArguments.Any(n => n.Key == "Versioned" && n.Value.Value is true);
        var optIn = versioned || ctrlPrefix.Length > 0;
        var globalPrefix = optIn
            ? (s.ContainingAssembly.GetAttributes()
                   .FirstOrDefault(a => a.ClassName() == "Neemle.ApiLite.ApiRoutePrefixAttribute")
                   is { ConstructorArguments.Length: > 0 } gp ? gp.ConstructorArguments[0].Value as string ?? ApiRoutePrefixDefault.Value : ApiRoutePrefixDefault.Value)
            : "";
        return (optIn, globalPrefix, ctrlPrefix);
    }

    internal static bool HasSkipTenantResolution(INamedTypeSymbol s) => HasControllerFlag(s, "SkipTenantResolution");

    internal static bool HasSkipResourceGates(INamedTypeSymbol s) =>
        HasControllerFlag(s, "SkipResourceGates") || HasSkipTenantResolution(s);

    private static bool HasControllerFlag(INamedTypeSymbol s, string name)
    {
        var acAttr = s.GetAttributes().FirstOrDefault(a => a.ClassName() == "Neemle.ApiLite.ApiControllerAttribute");
        return acAttr is not null && acAttr.NamedArguments.Any(n => n.Key == name && n.Value.Value is true);
    }

    internal static string CombineRoute(params string[] parts)
    {
        var segs = parts.SelectMany(p => p.Split('/')).Where(x => x.Length > 0);
        var joined = string.Join("/", segs);
        return joined.Length == 0 ? "/" : "/" + joined;
    }

    internal static string? OutcomeCarrier(ITypeSymbol returnType) =>
        OutcomeShape(returnType) is { } outcome ? outcome.ConstructedFrom.ToDisplayString() : null;

    internal static string? OutcomeOkTypeName(ITypeSymbol returnType) =>
        OutcomeShape(returnType) is { } outcome ? BodyTypeName(outcome.TypeArguments[0]) : null;

    // An outcome type that states the status of its OK answer (Outcome<T>.OkStatusCode: 201 for Created, 200 otherwise) is
    // answered with that status; a bound outcome type without the property is answered 200 as before.
    internal static bool OutcomeCarriesOkStatus(ITypeSymbol returnType) =>
        OutcomeShape(returnType) is { } outcome
        && outcome.GetMembers("OkStatusCode").OfType<IPropertySymbol>().Any(p =>
            !p.IsStatic && p.DeclaredAccessibility == Accessibility.Public && p.Type.SpecialType == SpecialType.System_Int32);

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

    // The query type of a parameter and whether it may be absent are decided in ParameterRoles, with its roles.
    internal static string? QueryTypeOf(ITypeSymbol type) => ParameterRoles.QueryTypeOf(type);

    internal static bool IsOptionalQuery(ITypeSymbol type) => ParameterRoles.IsOptionalQuery(type);

    // The parameter's symbol is resolved here and used here: only the problem it states leaves this method.
    private static ApiParamProblem? CheckParameter(
        Compilation compilation, (ParameterSyntax Left, ApiLiteBindings Right) declaration, CancellationToken cancellation) =>
        compilation.ReadDeclared<IParameterSymbol, ApiParamProblem?>(
            declaration.Left, cancellation, symbol => CheckUsage(symbol, declaration.Right));

    private static ApiParamProblem? CheckUsage(IParameterSymbol p, ApiLiteBindings b)
    {
        // The declaration was found by the attribute's name, so the attribute is there to read.
        var doc = ApiParams.Read(p)!;

        if (p.ContainingSymbol is not IMethodSymbol m)
            return Inert(p.Name, "?", "it is not a parameter of a method");

        var name = p.Name;
        var method = m.Name;
        var type = m.ContainingType;

        if (!HasAttr(type, "Neemle.ApiLite.ApiControllerAttribute"))
            return Inert(name, method,
                "the declaring type carries no [ApiController], so no REST generator ever reads this method "
                + "and neither the OpenAPI document nor any runtime check would exist");

        var verb = m.GetAttributes().FirstOrDefault(a => a.ClassName() is
            "Neemle.ApiLite.GetAttribute" or "Neemle.ApiLite.PostAttribute" or "Neemle.ApiLite.PutAttribute" or "Neemle.ApiLite.DeleteAttribute");
        var published = verb is { ConstructorArguments.Length: > 0 };

        var mcp = m.GetAttributes().Any(a => a.ClassName() == McpToolGenerator.ToolAttribute);
        if (!published && !mcp)
            return Inert(name, method,
                "the method carries no [Get]/[Post]/[Put]/[Delete] route attribute and no [McpTool], so it is "
                + "not a published action and has no parameters to describe");

        var (optIn, globalPrefix, ctrlPrefix) = ReadRoutePrefix(type);
        var rawRoute = published ? verb!.ConstructorArguments[0].Value as string ?? "/" : "";
        var route = optIn && published ? CombineRoute(globalPrefix, ctrlPrefix, rawRoute) : rawRoute;
        var tokens = RouteTokenReader.Names(route).ToImmutableHashSet(System.StringComparer.OrdinalIgnoreCase);

        var role = ParameterRoles.Of(p, tokens);
        if (role == ParameterRole.Current)
            return Inert(name, method,
                "a [CurrentUser] parameter is supplied by the authenticator from the caller's token, never "
                + "sent by the caller, so no surface publishes it and no check would be reachable");

        if (role == ParameterRole.Pat)
            return Inert(name, method,
                "a [CurrentPat] parameter is the token that authenticated the call — the MCP wrapper hands it "
                + "over and the REST pipeline has none to hand — so it is never an argument a caller sends, and "
                + "neither surface publishes it");

        if (role == ParameterRole.Context)
            return Inert(name, method,
                "an HttpContext parameter is the request itself, not a value a caller supplies");

        if (role == ParameterRole.Token)
            return Inert(name, method,
                "a CancellationToken parameter is the abort token of the request, handed over by the pipeline and "
                + "never sent by the caller, so no surface publishes it");

        string kind;
        string? queryType = null;
        if (role == ParameterRole.Route) kind = "route";
        else if (role == ParameterRole.Query) { kind = "query"; queryType = QueryTypeOf(p.Type); }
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

    internal static bool HasInertParameterValidation(IParameterSymbol p) =>
        p.GetAttributes().Any(a => ValidationKinds.IsValidationAttribute(a.AttributeClass));

    internal static CsExpression RouteParamExpr(ApiLiteBindings b, string paramName, string typeFull, bool tenantHookRan, bool scopeHookRan) =>
        EndpointEmit.RouteParam(b, paramName, typeFull, tenantHookRan, scopeHookRan);

    internal static bool HasAttr(ISymbol s, string name) =>
        s.GetAttributes().Any(a => a.ClassName() == name);

    // The first argument of an attribute the symbol carries (HasAttr), null when it is not a string or there is none.
    internal static string? AttrArg(ISymbol s, string name) =>
        s.GetAttributes().First(x => x.ClassName() == name).ConstructorArguments is { Length: > 0 } arguments
            ? arguments[0].Value as string
            : null;

    private const string AuditNeedsAHook =
        "the declaration requires [RequirePermission] and an authenticated action whose route names a declared "
        + "model route token of a model that has no parent";

    private static PermissionDenialAuditDeclaration? ValidatePermissionDenialAudit(
        SourceProductionContext spc, Action action, ModelHookPlan? plan, bool rootModelHookRan)
    {
        if (action.PermissionDenialAudits.IsDefaultOrEmpty) return null;

        string? reason = null;
        if (action.PermissionDenialAudits.Length != 1)
            reason = "exactly one [AuditPermissionDenial] declaration is allowed";

        var declaration = action.PermissionDenialAudits[0];
        if (reason is null) reason = HookReason(action, plan, rootModelHookRan);
        if (reason is null && (string.IsNullOrWhiteSpace(declaration.EntityType)
                               || string.IsNullOrWhiteSpace(declaration.Attempted)))
            reason = "entityType and attempted must be non-blank compile-time strings";

        if (reason is null && declaration.EntityIdRouteParameter is { } entityIdParameter)
        {
            if (string.IsNullOrWhiteSpace(entityIdParameter))
                reason = "EntityIdRouteParameter must be omitted or name one Guid route parameter";
            else
            {
                var routeTokenCount = RouteTokenReader.Names(action.Route)
                    .Count(name => string.Equals(name, entityIdParameter, System.StringComparison.OrdinalIgnoreCase));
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

    private static string? HookReason(Action action, ModelHookPlan? plan, bool rootModelHookRan)
    {
        if (action.Permission is null || !action.ModelHookRuns)
            return action.SkipResourceGates
                ? AuditNeedsAHook + "; the controller skips resource gates, so no model hook runs for it"
                : AuditNeedsAHook;
        if (plan is { Audit: not null }) return null;
        if (!rootModelHookRan)
            return action.RootModelHookRuns
                ? "the route names a model token whose hook leaves no id the runtime audit record can carry; "
                    + "declare [assembly: ApiLiteDenialAudit], which binds the ids it needs by name"
                : AuditNeedsAHook;
        return plan is not null && !ModelHooks.IsGuid(plan.Root.IdType)
            ? "the id of the model that has no parent is not a Guid, which the runtime audit record carries; "
                + "declare [assembly: ApiLiteDenialAudit], which binds the ids it needs by name"
            : null;
    }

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

    internal static readonly DiagnosticDescriptor MoreThanOneModelToken = new(
        "APILITE002", "Route names more than one declared model route token",
        "Route '{0}' names more than one declared model route token; the generated model gate hook assumes " +
        "exactly one or none — add an explicit reconciliation branch before a route may name several",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor InertChildModelGate = new(
        "APILITE004", "A gate of a child model cannot take effect on this action",
        "Action '{0}' (route '{1}') carries the gate attribute {2} of a model that has a parent, but the " +
        "generated model gate does not run for it — the combined route names no route token of that model, " +
        "or the controller skips resource gates, or the action is not authenticated (no [Authorize], no " +
        "[RequirePermission], no [CurrentUser] parameter) — so NO gate is emitted at all, while the attribute " +
        "still reads as a gate",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor InertRootModelGate = new(
        "APILITE020", "A gate of a root model cannot take effect on this action",
        "Action '{0}' (route '{1}') carries the gate attribute {2} of a model that has no parent, but the " +
        "generated model gate does not run for it — the combined route names no route token of that model, " +
        "or the controller skips resource gates, or the action is not authenticated (no [Authorize], no " +
        "[RequirePermission], no [CurrentUser] parameter) — so NO gate is emitted at all, while the attribute " +
        "still reads as a gate. This is the same class of failure as APILITE004 for a gate of a child model.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor BothTenantPredicateAttributes = new(
        "APILITE021", "An action cannot carry more than one gate attribute",
        "Action '{0}' (route '{1}') carries more than one gate attribute. Exactly one gate substitutes for the " +
        "default question the generated model gate asks, never a composition of two or more — pick the one " +
        "gate this action actually needs. A gate whose host method already expresses a disjunction inside its " +
        "own single question is one gate; it is not a second arm to combine with another.",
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

    internal static readonly DiagnosticDescriptor UncheckedBodyValidation = new(
        "APILITE030", "A request body's validation attributes are not checked",
        "Body parameter '{0}' of action '{1}' (route '{2}') has type '{3}', whose Neemle.ApiLite.Validation " +
        "attributes are not checked because {4}: no validator is generated for it. Validate the body in the action, " +
        "or use a non-generic body type declared in this project.",
        "ApiLite", DiagnosticSeverity.Warning, true);

    internal static readonly DiagnosticDescriptor InertParameterValidation = new(
        "APILITE006", "A Neemle.ApiLite.Validation attribute on an action parameter does nothing",
        "Parameter '{0}' of action '{1}' (route '{2}') carries a Neemle.ApiLite.Validation attribute " +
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
        "APILITE006 exists to prevent for Neemle.ApiLite.Validation's parameter-targeted attributes. Move the " +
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

    internal static readonly DiagnosticDescriptor PermissionWithoutModel = new(
        "APILITE019", "A permission that needs a model id has no authenticated model gate",
        "Action '{0}' (route '{1}') requires permission '{2}', but no declared model gate runs for it: the " +
        "route names no declared model route token, or the action is not authenticated, or the controller " +
        "skips resource gates. The permission is treated as model-bound, so the runtime authorizer would " +
        "always deny it without a validated model id.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor ModelRouteNotAuthenticated = new(
        "APILITE040", "A declared model route token on an action that authenticates nobody",
        "Action '{0}' (route '{1}') names a declared model route token but does not authenticate: it has no " +
        "[Authorize], no [RequirePermission] and no [CurrentUser] parameter, so the model gate hook never runs " +
        "and any caller, signed in or not, reaches another model's data. Add [Authorize] (a class [Authorize] " +
        "counts) so the endpoint answers 401 first and the model check follows, or take the token out of the " +
        "route.",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal sealed record Controller(string Namespace, string Type, EquatableArray<string> CtorDeps, EquatableArray<Action> Actions);
    internal sealed record Action(string Verb, string Route, string RawRoute, bool HasLeadingSlash, string Name,
        bool Authorize, string? Permission, EquatableArray<PermissionDenialAuditDeclaration> PermissionDenialAudits,
        EquatableArray<AParam> Params, bool HasTenantToken, bool HasScopeToken,
        string? OutcomeCarrier = null, string? OutcomeOkTypeName = null,
        EquatableArray<string> RouteTokens = default, EquatableArray<GateUse> Gates = default,
        bool SkipResourceGates = false, string? OutcomeOkTypeFull = null, bool OutcomeOkStatus = false,
        bool NamesRootModelToken = false)
    {
        internal EquatableArray<string> HookTokens => SkipResourceGates ? EquatableArray<string>.Empty : RouteTokens;

        internal bool ModelHookRuns => Authorize && HookTokens.Length > 0;

        internal bool RootModelHookRuns => ModelHookRuns && NamesRootModelToken;

        internal Action Resolve(ApiLiteBindings b) => RouteTokens.IsDefault
            ? this
            : this with
            {
                HasTenantToken = CarriesToken(b.TenantRouteToken),
                HasScopeToken = CarriesToken(b.ScopeRouteToken),
            };

        private bool CarriesToken(string token) => !SkipResourceGates && token.Length > 0
            && RouteTokens.Contains(token, System.StringComparer.OrdinalIgnoreCase);
    }
    internal sealed record PermissionDenialAuditDeclaration(
        string? EntityType, string? Attempted, string? EntityIdRouteParameter);
    internal sealed record AParam(string Name, string TypeFull, string Kind, string? BodyTypeName, bool Validate = false,
        string? QueryType = null, bool QueryRequired = false, bool InertValidation = false, ApiParamDoc? Doc = null,
        bool Nullable = false, EquatableArray<EndpointEmit.MapValueCheck> Maps = default,
        bool ValidateUnderlying = false, string? ModelToken = null);


    private static ImmutableArray<EndpointEmit.MapValueCheck> MapValueChecks(ITypeSymbol type) =>
        type is INamedTypeSymbol named
            ? named.GetMembers().OfType<IPropertySymbol>()
                .Where(x => WireMembers.IsRequestMember(x) && WireMembers.GetterReachable(x))
                .Select(x => (Property: x, Verdict: ConfiguredMapContainer.Marks(x)))
                .Where(x => x.Verdict is not null)
                .Select(x => new EndpointEmit.MapValueCheck(
                    x.Property.Name, Casing.Camel(x.Property.Name),
                    x.Verdict!.ArrayValuesAllowed, x.Verdict.ObjectValuesAllowed))
                .ToImmutableArray()
            : ImmutableArray<EndpointEmit.MapValueCheck>.Empty;

    internal sealed record ApiParamProblem(string Parameter, string Method, string Reason, bool Inert);
}
