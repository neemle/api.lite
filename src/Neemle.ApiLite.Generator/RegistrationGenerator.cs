using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Builders;
using Neemle.CSharpComposer.Model;
using Neemle.CSharpComposer.Rendering;
using SecuredTools = System.Collections.Generic.List<
    (Microsoft.CodeAnalysis.IMethodSymbol Tool, Neemle.ApiLite.Generator.ActionSecurity.Security Security)>;

namespace Neemle.ApiLite.Generator;

[Generator]
public sealed class RegistrationGenerator : IIncrementalGenerator
{
    internal const string Hint = "ApiLite.Registration.g.cs";
    internal const string McpHint = "ApiLite.McpRegistration.g.cs";

    private const string Runtime = "global::Neemle.ApiLite.";
    private const string McpHostBase = "Neemle.ApiLite.McpHost";
    private const string McpCaller = "Neemle.ApiLite.McpCaller";
    internal const string ModuleInitializer = "global::System.Runtime.CompilerServices.ModuleInitializer";
    private const int NamedActions = 3;

    // The name of the step that reads a controller into a registration seam: tracked so a test can see what it holds.
    internal const string ReadStep = "ApiLiteRegistrationRead";
    internal const string IdentityStep = "ApiLiteRegistrationIdentity";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var standDown = context.Flag();
        var bindings = context.AnalyzerConfigOptionsProvider.Select(static (o, _) => ApiLiteBindings.From(o.GlobalOptions));
        var declarations = DeclarationProvider.Read(context, standDown);
        RemovedAuthorizerMember.Register(context, standDown);
        UnaskedGate.Register(context, standDown, declarations);
        var controllers = context.SyntaxProvider
            .ForAttributeWithMetadataName("Neemle.ApiLite.ApiControllerAttribute",
                static (n, _) => n is ClassDeclarationSyntax,
                static (ctx, _) => (ClassDeclarationSyntax)ctx.TargetNode)
            .Combine(declarations)
            .ReadNodesUnlessStoodDown(standDown, context.CompilationProvider, static (c, pair, cancellation) =>
                c.ReadDeclared<INamedTypeSymbol, Seam?>(pair.Left, cancellation, s => Read(s, pair.Right)))
            .WithTrackingName(ReadStep)
            .Where(static x => x is not null)
            .Select(static (x, _) => x!)
            .Collect();
        var identity = context.CompilationProvider.ReadUnlessStoodDown(
            standDown, static (c, _) => (Token: ApiGenerator.AsmToken(c), Name: c.AssemblyName ?? "App"),
            (Token: "", Name: ""))
            .WithTrackingName(IdentityStep);

        context.RegisterApiLiteOutput(controllers.Combine(identity).Combine(bindings).Combine(declarations),
            static (spc, pair) => EmitModule(
                spc, pair.Left.Left.Left, pair.Left.Left.Right.Token, pair.Left.Left.Right.Name, pair.Left.Right,
                pair.Right));

        var hosts = context.SyntaxProvider
            .ForAttributeWithMetadataName(McpToolGenerator.HostAttribute,
                static (n, _) => n is ClassDeclarationSyntax,
                static (ctx, _) => SymbolNames.MetadataName((INamedTypeSymbol)ctx.TargetSymbol))
            .Collect();

        context.RegisterApiLiteOutput(
            hosts.Combine(context.CompilationProvider).Combine(bindings).Combine(declarations),
            static (spc, pair) => EmitMcpHost(
                spc, pair.Left.Left.Left, pair.Left.Left.Right, pair.Left.Right, pair.Right));
    }

    private static void EmitModule(
        SourceProductionContext spc, ImmutableArray<Seam> controllers, string token, string assembly,
        ApiLiteBindings b, ModelDeclarations declarations)
    {
        if (controllers.IsDefaultOrEmpty) return;

        var generated = "global::" + CsEmit.GeneratedNamespace + ".";
        var module = EmitModule(controllers, b.AdmissionStage, declarations, requirements => New(
            Runtime + "ApiLiteModule",
            new[]
            {
                Cs.Literal(assembly),
                Cs.Lambda(CsEmit.TypeReference(generated + token + "Endpoints").Member("MapApi").Call(Cs.Id("app")), Cs.LambdaParameter("app")) with { IsStatic = true },
                CsEmit.TypeReference(generated + token + "OpenApi").Member("Paths"),
                CsEmit.TypeReference(generated + token + "OpenApi").Member("Schemas"),
            }.Concat(requirements).ToArray()));

        var code = CsEmit.Document(CsEmit.GeneratedNamespace).Class(token + "Registration").Internal().Static()
            .Method(Cs.Void, "Register").Internal().Static().Attribute(Cs.Attribute(Cs.Type(ModuleInitializer)))
            .Body(Cs.Statement(CsEmit.TypeReference(Runtime + "ApiLiteRegistry").Member("Register").Call(module))).End()
            .End().Render();
        spc.AddSource(Hint, code);
    }

    internal static CsExpression EmitModule(
        IEnumerable<Seam> controllers, string admissionStage, ModelDeclarations declarations,
        System.Func<List<CsExpression>, CsExpression> module)
    {
        var needed = new ServiceNeeds([], new Dictionary<string, CsType>(System.StringComparer.Ordinal), []);
        foreach (var seam in controllers.OrderBy(
            s => s.Controller.Namespace + "." + s.Controller.Type, System.StringComparer.Ordinal))
        {
            AddConstructorNeeds(needed, seam);
            foreach (var a in seam.Controller.Actions)
            {
                var site = seam.Controller.Type + "." + a.Name;
                var plan = ModelHooks.Plan(a, declarations);
                AddCallerNeeds(needed, seam.Controller, a, admissionStage);
                AddPlanNeeds(needed, a, plan, site);
                if (a.Permission is not null && plan?.Root.Methods.Permission is null)
                    needed.Needs.Add(("Neemle.ApiLite.IAuthorizer", site));
            }
        }

        return module(Grouped(needed));
    }

    private static void AddConstructorNeeds(ServiceNeeds needed, Seam seam)
    {
        foreach (var (key, type) in seam.Dependencies)
        {
            needed.Types[key] = ToCs(type);
            needed.Needs.Add((key, seam.Controller.Type + " (constructor)"));
        }
    }

    private static void AddCallerNeeds(
        ServiceNeeds needed, ApiGenerator.Controller c, ApiGenerator.Action a, string admissionStage)
    {
        var site = c.Type + "." + a.Name;
        needed.Needs.Add((admissionStage, site));
        if (!a.Authorize) return;
        needed.Needs.Add(("Neemle.ApiLite.IAuthenticator", site));
        if (a.Schemes is { } schemes) needed.Restricted.Add((RestrictedSite(c, a), schemes));
    }

    private static void AddPlanNeeds(ServiceNeeds needed, ApiGenerator.Action a, ModelHookPlan? plan, string site)
    {
        if (plan is null) return;
        needed.Needs.AddRange(
            plan.Services(a.Permission is not null).Select(service => (ModelHooks.Plain(service), site)));
        if (a.Permission is null || a.PermissionDenialAudits.IsDefaultOrEmpty || plan.Audit is not { } audit) return;
        needed.Needs.Add((ModelHooks.Plain(audit.Service), site));
    }

    private static string Sites(IEnumerable<string> sites)
    {
        var distinct = sites.Distinct(System.StringComparer.Ordinal).ToList();
        var named = string.Join(", ", distinct.Take(NamedActions));
        return distinct.Count > NamedActions ? named + " and " + (distinct.Count - NamedActions) + " more" : named;
    }

    private static void EmitMcpHost(
        SourceProductionContext spc, ImmutableArray<string> hostNames, Compilation c, ApiLiteBindings b,
        ModelDeclarations declarations)
    {
        if (hostNames.Length != 1 || c.GetTypeByMetadataName(hostNames[0]) is not { } host) return;
        if (host.ContainingType is not null || host.IsGenericType || !DerivesFrom(host, McpHostBase)) return;
        if (b.McpToolSpec != ApiLiteBindings.Default.McpToolSpec) return;
        var events = McpEventDeclarations.Read(c, b);
        McpEventDiagnostics.Report(spc, c, events);
        var served = AnyTool(c);
        if (!served && events.Count == 0) return;
        if (!host.InstanceConstructors.Any(x => x.DeclaredAccessibility == Accessibility.Public && x.Parameters.Length == 0)) return;

        var tools = new SecuredTools(
            McpToolGenerator.Actions(c).Select(t => (Tool: t, Security: ActionSecurity.Of(t, declarations))));
        var registration = McpRegistration(host, c, b, declarations, tools, events);
        var cls = WithRefusals(McpHostClass(host), host, declarations);
        cls = served
            ? WithTools(cls, host, registration, AuthenticatedTools(tools), ToolAccess(tools))
            : WithRegistration(cls, registration);
        if (events.Count > 0)
            cls = cls.Property(McpEventEmit.ListType, "EventTypes").Protected().Override()
                .Expression(McpEventEmit.Array(events)).End();
        spc.AddSource(McpHint, cls.End().Render());
    }

    private static CsExpression McpRegistration(
        INamedTypeSymbol host, Compilation c, ApiLiteBindings b, ModelDeclarations declarations,
        SecuredTools tools, IReadOnlyList<McpEventDeclarations.Declared> events)
    {
        var create = Cs.Lambda(New("global::" + host.ToDisplayString()), Cs.LambdaParameter("services"))
            with { IsStatic = true };
        var registered = new List<CsExpression>
            { Cs.Literal(c.AssemblyName ?? "App"), Cs.Literal(host.ToDisplayString()), create };
        var needed = McpRequirements(tools, b, declarations);
        if (declarations.Audit is { } audit)
            AddRefusalNeeds(needed.Needs, ModelHooks.Plain(audit.Service), host.ToDisplayString(), events);
        var requirements = Grouped(needed);
        if (requirements.Count > 0) registered.Add(McpToolEmit.ArrayOf(
            Cs.Type(Runtime + "ApiLiteRequirement"), requirements.ToArray()));
        return New(Runtime + "ApiLiteMcpHostRegistration", registered.ToArray());
    }

    // The tools whose callers must be users, as the condition the host asks before it reads a call's arguments.
    private static CsExpression AuthenticatedTools(SecuredTools tools)
    {
        var names = tools.Where(t => t.Security.Authorize).Select(t => ToolName(t.Tool))
            .Distinct(System.StringComparer.Ordinal).OrderBy(n => n, System.StringComparer.Ordinal)
            .Select(n => Cs.ConstantPattern(Cs.Literal(n!))).ToList();
        return names.Count == 0 ? Cs.Literal(false) : McpToolEmit.Is(Cs.Id("tool"), McpToolEmit.AnyOf(names));
    }

    private static CsExpression ToolAccess(SecuredTools tools) =>
        McpToolEmit.AccessTable(tools.Select(t => McpToolGenerator.AccessRow(ToolName(t.Tool)!, t.Tool, t.Security)));

    private static readonly CsType CatalogueType =
        Cs.Generic("global::System.Collections.Generic.IReadOnlyList", Cs.Type(Runtime + "McpToolSpec"));

    private static readonly CsType SchemasType = Cs.Generic(
        "global::System.Collections.Generic.IReadOnlyDictionary", Cs.Type<string>(), Cs.Type<string>());

    private static readonly CsType DispatchType =
        Cs.Nullable(Cs.Generic("global::System.Threading.Tasks.Task", Cs.Type<string>()));

    private static readonly CsType AccessTableType = Cs.Generic(
        "global::System.Collections.Generic.IReadOnlyDictionary", Cs.Type<string>(),
        Cs.Type(Runtime + "McpGeneratedToolAccess"));

    private static TypeBuilder<FileBuilder> McpHostClass(INamedTypeSymbol host)
    {
        var document = Cs.Document().Header(CsEmit.Header).Nullable(NullableMode.Enable);
        if (!host.ContainingNamespace.IsGlobalNamespace)
            document = document.Namespace(host.ContainingNamespace.ToDisplayString());
        return document.Class(host.Name).Partial();
    }

    private static TypeBuilder<FileBuilder> WithRegistration(
        TypeBuilder<FileBuilder> cls, CsExpression registration) =>
        cls.Method(Cs.Void, "ApiLiteRegister").Internal().Static().Attribute(Cs.Attribute(Cs.Type(ModuleInitializer)))
            .Body(Cs.Statement(CsEmit.TypeReference(Runtime + "ApiLiteRegistry").Member("RegisterMcpHost")
                .Call(registration))).End();

    // What a host with tools is given: the catalogue, the schemas and the access table, and the dispatcher. A host
    // with event types only is given none of them, so McpHost's empty defaults stand.
    private static TypeBuilder<FileBuilder> WithTools(
        TypeBuilder<FileBuilder> cls, INamedTypeSymbol host, CsExpression registration, CsExpression authenticated,
        CsExpression access)
    {
        var fields = cls
            .Field(CatalogueType, "ApiLiteCatalogue").Private().Static().ReadOnly()
            .Initialize(Cs.Id("GeneratedCatalogue").Call()).End()
            .Field(SchemasType, "ApiLiteOutputSchemas").Private().Static().ReadOnly()
            .Initialize(Cs.Id("GeneratedOutputSchemas").Call()).End()
            .Field(AccessTableType, "ApiLiteToolAccess").Private().Static().ReadOnly()
            .Initialize(access).End();
        var members = WithRegistration(fields, registration)
            .Property(CatalogueType, "Catalogue").Protected().Override().Expression(Cs.Id("ApiLiteCatalogue")).End()
            .Property(SchemasType, "OutputSchemas").Protected().Override()
            .Expression(Cs.Id("ApiLiteOutputSchemas")).End()
            .Property(AccessTableType, "ToolAccess").Protected().Override()
            .Expression(Cs.Id("ApiLiteToolAccess")).End()
            .Method(Cs.Type<bool>(), "RequiresAuthentication").Protected().Override()
            .Parameter(Cs.Type<string>(), "tool").Expression(authenticated).End();
        return WithDispatch(members, host);
    }

    // The override that hands a refusal the library decides to the declared denial audit. None without a declaration,
    // and none where the host or a base of it wrote an override of its own. Every other host of a declaring project has
    // it, whatever it declares: a tool or an event type added at run time can be refused too.
    private static TypeBuilder<FileBuilder> WithRefusals(
        TypeBuilder<FileBuilder> cls, INamedTypeSymbol host, ModelDeclarations declarations)
    {
        if (declarations.Audit is not { } audit || DeclaresRefusals(host)) return cls;
        return cls.Method(Cs.Type("global::System.Threading.Tasks.Task"), "ApiLiteRefused").Protected().Override()
            .Parameter(Cs.Type("global::System.IServiceProvider"), "services")
            .Parameter(Cs.Type("global::System.Guid"), "actor").Parameter(Cs.Type<string>(), "entityType")
            .Parameter(Cs.Type<string>(), "attempted")
            .Expression(McpToolGenerator.RefusalRecord(
                audit, Cs.Id("services"), Cs.Id("actor"), Cs.Id("entityType"), Cs.Id("attempted")))
            .End();
    }

    private static bool DeclaresRefusals(INamedTypeSymbol host)
    {
        // The caller has established that the host derives from McpHost, so the walk ends there.
        for (var type = host; type!.ToDisplayString() != McpHostBase; type = type.BaseType)
            if (type.GetMembers("ApiLiteRefused").OfType<IMethodSymbol>().Any(OverridesRefusalHook)) return true;
        return false;
    }

    // An override of McpHost's own member: the chain of overridden methods ends there. A method that only has its name,
    // and an override of such a method, is not one.
    private static bool OverridesRefusalHook(IMethodSymbol method)
    {
        var root = method;
        while (root.OverriddenMethod is { } overridden) root = overridden;
        return method.IsOverride && root.ContainingType.ToDisplayString() == McpHostBase;
    }

    // The override of the seven-parameter Dispatch (the one that carries the request's token) is the generator's
    // unless the host wrote a Dispatch of its own with the library's parameters: the host's is then the dispatcher,
    // and emitting another would either not compile or, for the six-parameter one, bypass the host's.
    private static TypeBuilder<FileBuilder> WithDispatch(TypeBuilder<FileBuilder> cls, INamedTypeSymbol host)
    {
        if (DeclaresDispatch(host)) return cls;
        return cls.Method(DispatchType, "Dispatch").Protected().Override()
            .Parameter(Cs.Type<string>(), "name").Parameter(Cs.Type("global::System.IServiceProvider"), "services")
            .Parameter(Cs.Type(Runtime + "McpCaller"), "caller").Parameter(Cs.Type<string>(), "id")
            .Parameter(Cs.Type("global::System.Guid"), "userId")
            .Parameter(Cs.Type("global::System.Text.Json.JsonElement"), "arguments")
            .Parameter(Cs.Type("global::System.Threading.CancellationToken"), "cancellationToken")
            .Expression(Cs.Id("GeneratedToolWithToken").Call(
                Cs.Id("name"), Cs.Id("services"), Cs.Id("caller"), Cs.Id("id"), Cs.Id("userId"), Cs.Id("arguments"),
                Cs.Id("cancellationToken")))
            .End();
    }

    private static readonly string[] SixParameterDispatch =
    [
        "string", "System.IServiceProvider", McpCaller, "string", "System.Guid", "System.Text.Json.JsonElement",
    ];

    private static readonly string[] SevenParameterDispatch =
        [.. SixParameterDispatch, "System.Threading.CancellationToken"];

    // The host's own declaration (every part of it, never a base) of an override with the parameter types of one of the
    // two Dispatch overloads of McpHost. The types and the override decide, not the name: another method that is called
    // Dispatch is not one, and a method that does not override (private, new) must not silence the generator, or the
    // host's tools would be answered by McpHost's default with no diagnostic instead of the loud CS0111 of a duplicate.
    private static bool DeclaresDispatch(INamedTypeSymbol host) =>
        host.GetMembers("Dispatch").OfType<IMethodSymbol>().Where(m => m.IsOverride)
            .Select(m => m.Parameters.Select(p => p.Type.ToDisplayString()))
            .Any(types => types.SequenceEqual(SixParameterDispatch) || types.SequenceEqual(SevenParameterDispatch));

    // The services a private MCP tool needs that no default supplies, named by the tool, grouped by service: the same
    // services (IAuthenticator, IAuthorizer, the declared audit) the REST endpoints with the same attributes need.
    private static ServiceNeeds McpRequirements(SecuredTools tools, ApiLiteBindings b, ModelDeclarations declarations)
    {
        var needs = new List<(string Service, string Site)>();
        // A mapper's type is taken from its symbol: a token nested in a generic class is no name to read back.
        var types = new Dictionary<string, CsType>(System.StringComparer.Ordinal);
        var restricted = new List<(string Site, string Schemes)>();
        foreach (var (tool, security) in tools)
        {
            var site = $"{tool.ContainingType.Name}.{tool.Name} (MCP tool {ToolName(tool)})";
            // A stage the host binds itself is registered by the host, or the stage is silently skipped on MCP while
            // REST refuses to start. The default stage is registered by AddApiLite, so it asks nothing of the host.
            if (b.AdmissionStage != ApiLiteBindings.Default.AdmissionStage) needs.Add((b.AdmissionStage, site));
            if (security.Authorize) needs.Add(("Neemle.ApiLite.IAuthenticator", site));
            if (security.Schemes is { } schemes)
                restricted.Add(($"{tool.ContainingType.ToDisplayString()}.{tool.Name} (MCP tool {ToolName(tool)})", schemes));
            // A call refused for its provider, or for want of a token the action cannot run without, is handed to the
            // declared audit.
            if (declarations.Audit is { } refusals
                && (security.Schemes is not null || McpToolGenerator.RequiredTokens(tool).Any()))
                needs.Add((ModelHooks.Plain(refusals.Service), site));
            foreach (var token in McpToolGenerator.RequiredTokens(tool))
            {
                var mapper = McpToolGenerator.MapperType(token);
                var name = McpToolGenerator.MapperName(token);
                types[name] = mapper;
                needs.Add((name, site));
            }
            needs.AddRange(McpToolGenerator.DeclaredServices(tool, security, declarations)
                .Select(service => (ModelHooks.Plain(service), site)));
            if (security.Permission is not null && McpToolGenerator.AsksPlainQuestion(tool, declarations))
                needs.Add(("Neemle.ApiLite.IAuthorizer", site));
            if (security.Permission is not null && !security.DenialAudits.IsDefaultOrEmpty
                && declarations.Audit is { } audit)
                needs.Add((ModelHooks.Plain(audit.Service), site));
            if (McpToolGenerator.WriteAuditService(tool, declarations) is { } written) needs.Add((written, site));
        }
        return new ServiceNeeds(needs, types, restricted);
    }

    // What a module or a host asks for, before the sites are grouped by service.
    private sealed record ServiceNeeds(
        List<(string Service, string Site)> Needs, Dictionary<string, CsType> Types,
        List<(string Site, string Schemes)> Restricted);

    private static List<CsExpression> Grouped(ServiceNeeds needed) =>
        needed.Needs.GroupBy(n => n.Service, System.StringComparer.Ordinal)
            .OrderBy(g => g.Key, System.StringComparer.Ordinal)
            .Select(g => New(
                Runtime + "ApiLiteRequirement",
                TypeOf(needed.Types.TryGetValue(g.Key, out var typed) ? typed : TypeOfName(g.Key)),
                Cs.Literal(Sites(g.Select(x => x.Site)))))
            .Concat(Restrictions(needed.Restricted))
            .ToList();

    // A caller with no user id who is refused an event type that needs one is handed to the declared audit. So is the
    // refusal of a tool or an event type added at run time, which no build sees: every host of a declaring project
    // needs the service, and is named itself when nothing it declares does.
    private static void AddRefusalNeeds(
        List<(string Service, string Site)> needs, string audit, string host,
        IReadOnlyList<McpEventDeclarations.Declared> events)
    {
        needs.AddRange(events.Where(e => e.Access is not null)
            .Select(e => (audit, $"{e.Type.Name} (MCP event {e.Name})")));
        if (!needs.Any(n => n.Service == audit)) needs.Add((audit, $"{host} (MCP refusals)"));
    }

    // A restricted action is named apart from every other: two controllers of one name, and the overloads of one method,
    // are told apart by the namespace, the verb and the route.
    private static string RestrictedSite(ApiGenerator.Controller c, ApiGenerator.Action a) =>
        $"{SymbolNames.Qualified(c.Namespace, c.Type)}.{a.Name} ({a.Verb.ToUpperInvariant()} {a.Route})";

    // One requirement per restricted action, beside the grouped ones: start-up checks its list against the providers.
    private static IEnumerable<CsExpression> Restrictions(IEnumerable<(string Site, string Schemes)> restricted) =>
        restricted.Distinct().Select(r => New(
            Runtime + "ApiLiteRequirement", TypeOf(TypeOfName("Neemle.ApiLite.IAuthenticator")),
            Cs.Literal(r.Site)) with
        {
            Initializer = McpToolEmit.Initializer(Cs.Assign(Cs.Id("Schemes"), Cs.Literal(r.Schemes))),
        });

    private static string? ToolName(IMethodSymbol tool) =>
        tool.GetAttributes().First(x => x.ClassName() == McpToolGenerator.ToolAttribute)
            .ConstructorArguments.FirstOrDefault().Value as string;

    private static bool DerivesFrom(INamedTypeSymbol type, string baseName)
    {
        for (var t = type.BaseType; t is not null; t = t.BaseType)
            if (t.ToDisplayString() == baseName) return true;
        return false;
    }

    private static bool AnyTool(Compilation c)
    {
        if (c.GetTypeByMetadataName(McpToolGenerator.ToolAttribute) is not { } marker) return false;
        var carrier = marker.ContainingAssembly.Name;
        var scanned = new List<IAssemblySymbol> { c.Assembly };
        foreach (var referenced in c.SourceModule.ReferencedAssemblySymbols)
            if (referenced.Name != carrier && referenced.Modules.Any(m => m.ReferencedAssemblies.Any(r => r.Name == carrier)))
                scanned.Add(referenced);
        return scanned.Any(a => HasTool(a.GlobalNamespace));
    }

    private static bool HasTool(INamespaceSymbol ns) =>
        ns.GetTypeMembers().Any(t => t.GetMembers().OfType<IMethodSymbol>()
            .Any(m => m.GetAttributes().Any(x => x.ClassName() == McpToolGenerator.ToolAttribute)))
        || ns.GetNamespaceMembers().Any(HasTool);

    private static CsExpression New(string type, params CsExpression[] arguments) =>
        new CsExpression(ExpressionKind.New, "", new Values<CsExpression>(arguments)) { Type = Cs.Type(type) };

    private static CsExpression TypeOf(CsType type) =>
        new CsExpression(ExpressionKind.TypeOf, "", Values<CsExpression>.Empty) { Type = type };

    // A dependency's type as the read stage states it, with no Composer type in it: the read stage and the model it
    // yields are loaded by the compiler even where the Composer is not (the analyzer of a pre-compiled project shares
    // this assembly), and the Composer type is built from this only where the module is written.
    internal sealed record TypeShape(string Kind, string Name, int Rank, EquatableArray<TypeShape> Arguments);

    internal sealed record Seam(
        ApiGenerator.Controller Controller, EquatableArray<(string Key, TypeShape Type)> Dependencies);

    // No seam for a controller without a public constructor: ApiGenerator reports it (APILITE050).
    internal static Seam? Read(
        INamedTypeSymbol controller, ModelDeclarations declarations,
        IEnumerable<(IMethodSymbol Method, Operation Operation)>? reads = null)
    {
        if (ApiGenerator.PublicConstructor(controller) is not { } ctor) return null;
        var dependencies = ctor.Parameters.Select(p => (Key(p.Type), Shape(p.Type))).ToImmutableArray();
        return new Seam(ApiGenerator.ReadController(controller, declarations, reads: reads), dependencies);
    }

    private static string Key(ITypeSymbol type) =>
        type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static TypeShape Shape(ITypeSymbol type)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                return new TypeShape("array", "", array.Rank, [Shape(array.ElementType)]);
            case INamedTypeSymbol nullable
                when nullable.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T:
                return new TypeShape("nullable", "", 0, [Shape(nullable.TypeArguments[0])]);
            case INamedTypeSymbol { IsTupleType: true } tuple:
                return new TypeShape(
                    "generic", "global::System.ValueTuple", 0, [.. tuple.TupleElements.Select(e => Shape(e.Type))]);
            case INamedTypeSymbol named:
                var name = "global::" + string.Join(".", Containers(named).Select(t => t.MetadataName.Split('`')[0]));
                return named.TypeArguments.Length == 0
                    ? new TypeShape("type", name, 0, [])
                    : new TypeShape("generic", name, 0, [.. named.TypeArguments.Select(Shape)]);
            default:
                return new TypeShape("type", type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), 0, []);
        }
    }

    private static CsType ToCs(TypeShape shape) => shape.Kind switch
    {
        "array" => Cs.Array(ToCs(shape.Arguments[0]), shape.Rank),
        "nullable" => Cs.Nullable(ToCs(shape.Arguments[0])),
        "generic" => Cs.Generic(shape.Name, shape.Arguments.Select(ToCs).ToArray()),
        _ => Cs.Type(shape.Name),
    };

    private static IEnumerable<ISymbol> Containers(INamedTypeSymbol type)
    {
        var chain = new List<ISymbol>();
        for (ISymbol? s = type; s is not null and not INamespaceSymbol { IsGlobalNamespace: true }; s = s.ContainingSymbol)
            chain.Add(s);
        chain.Reverse();
        return chain;
    }

    private static readonly HashSet<string> Keywords = new(System.StringComparer.Ordinal)
    {
        "bool", "byte", "sbyte", "char", "decimal", "double", "float", "int", "uint", "long", "ulong", "short", "ushort",
        "object", "string", "nint", "nuint",
    };

    internal static CsType TypeOfName(string display)
    {
        var name = display.Trim();
        if (name.EndsWith("?", System.StringComparison.Ordinal))
        {
            var inner = name.Substring(0, name.Length - 1);
            return Keywords.Contains(inner) && inner is not ("object" or "string") ? Cs.Nullable(TypeOfName(inner)) : TypeOfName(inner);
        }
        if (name.EndsWith("[]", System.StringComparison.Ordinal)) return Cs.Array(TypeOfName(name.Substring(0, name.Length - 2)));
        var open = name.IndexOf('<');
        if (open < 0) return Cs.Type(Keywords.Contains(name) ? name : "global::" + name);
        var arguments = new List<CsType>();
        var depth = 0;
        var start = open + 1;
        for (var i = start; i < name.Length - 1; i++)
        {
            if (name[i] == '<') depth++;
            else if (name[i] == '>') depth--;
            else if (name[i] == ',' && depth == 0)
            {
                arguments.Add(TypeOfName(name.Substring(start, i - start)));
                start = i + 1;
            }
        }
        arguments.Add(TypeOfName(name.Substring(start, name.Length - 1 - start)));
        return Cs.Generic("global::" + name.Substring(0, open), arguments.ToArray());
    }
}
