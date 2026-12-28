using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.CSharpComposer;

namespace Neemle.ApiLite.Generator;

[Generator]
public sealed class OpenApiGenerator : IIncrementalGenerator
{
    // The name of the step that reads a controller into an OpenAPI model: tracked so a test can see what it holds.
    internal const string ReadStep = "ApiLiteOpenApiRead";
    internal const string AsmTokenStep = "ApiLiteOpenApiAsmToken";
    internal const string ProseStep = "ApiLiteOpenApiProse";

    // The version of the document the fragments are written for; OpenApiDocument.Compose rewrites them for 3.1.
    private const string DocumentVersion = "3.0.3";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var standDown = context.Flag();
        var wire = context.AnalyzerConfigOptionsProvider.Select(
            static (o, _) => OpenApiWireSettings.From(o.GlobalOptions));
        var declarations = DeclarationProvider.Read(context, standDown);
        var publishExisting = ValidationOptions.Provider(context)
            .Select(static (options, _) => options.PublishExisting);
        var controllers = context.SyntaxProvider
            .ForAttributeWithMetadataName("Neemle.ApiLite.ApiControllerAttribute",
                static (n, _) => n is ClassDeclarationSyntax,
                static (ctx, _) => (ClassDeclarationSyntax)ctx.TargetNode)
            .Combine(declarations.Combine(wire).Combine(publishExisting))
            .ReadNodesUnlessStoodDown(standDown, context.CompilationProvider, static (c, pair, cancellation) =>
                c.ReadDeclared<INamedTypeSymbol, ControllerDoc>(
                    pair.Left, cancellation,
                    s => Read(s, pair.Right.Left.Left, pair.Right.Left.Right.In(c), pair.Right.Right)))
            .WithTrackingName(ReadStep)
            .Where(static x => x is not null)
            .Select(static (x, _) => x!)
            .Collect();

        var asmToken = context.CompilationProvider.ReadUnlessStoodDown(
            standDown, static (c, _) => ApiGenerator.AsmToken(c), "")
            .WithTrackingName(AsmTokenStep);
        var prose = context.CompilationProvider.ReadUnlessStoodDown(
            standDown, static (c, _) => MapProse.Read(c, MapProse.OpenApiKey), "")
            .WithTrackingName(ProseStep);
        context.RegisterApiLiteOutput(controllers.Combine(asmToken).Combine(prose),
            static (spc, pair) => Emit(spc, pair.Left.Left, pair.Left.Right, pair.Right));
    }

    private static ControllerDoc Read(
        INamedTypeSymbol s, ModelDeclarations declarations, OpenApiWireSettings wire, bool publishExisting)
    {
        var ops = new List<Op>();
        var reach = new Reach([], []);
        var body = new OpenApiBodySchema(wire, s.ContainingAssembly);

        foreach (var (m, verb, _, route, routeTokens) in ApiGenerator.VerbActions(s))
        {
            var tokens = RouteTokenReader.Names(route).ToImmutableArray();
            var security = ActionSecurity.Of(m, declarations, routeTokens);
            var authorize = ApiGenerator.HasAttr(s, ActionSecurity.AuthorizeAttribute)
                || ApiGenerator.HasAttr(m, ActionSecurity.AuthorizeAttribute)
                || m.Parameters.Any(p => ApiGenerator.HasAttr(p, ActionSecurity.CurrentUserAttribute));

            string? bodySchema = null;
            var queryParams = new List<QueryParam>();
            var routeDocs = new Dictionary<string, ApiParamDoc>(System.StringComparer.OrdinalIgnoreCase);
            var routeTypes = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var p in m.Parameters)
            {
                var role = ParameterRoles.Of(p, tokens);
                if (role is ParameterRole.Current or ParameterRole.Pat or ParameterRole.Context or ParameterRole.Token) continue;
                if (role == ParameterRole.Route)
                {
                    if (ApiParams.Read(p) is { } routeDoc) routeDocs[p.Name] = routeDoc;
                    routeTypes[p.Name] = OapiType(p.Type);
                    continue;
                }
                if (role == ParameterRole.Query)
                {
                    var queryType = ApiGenerator.QueryTypeOf(p.Type)!;
                    var doc = ApiParams.Read(p);
                    queryParams.Add(new QueryParam(
                        p.Name,
                        queryType == "multi" ? "string" : OapiType(p.Type),
                        queryType == "multi" && doc?.Single != true,
                        queryType != "multi" && !ApiGenerator.IsOptionalQuery(p.Type),
                        doc, queryType));
                    continue;
                }
                if (bodySchema is not null) continue;
                bodySchema = body.Root(p);
                var validated = Validated(p.Type, s.ContainingAssembly);
                reach.Unchecked.AddRange(OpenApiRuleReach.Referenced(bodySchema).Where(id => id != validated));
            }
            var routeParams = tokens
                .Select(t => new RouteParam(
                    t, routeDocs.TryGetValue(t, out var d) ? d : null,
                    routeTypes.TryGetValue(t, out var type) ? type : "string"))
                .ToImmutableArray();
            ops.Add(new Op(
                verb.ToLowerInvariant(), route, $"{s.Name}_{m.Name}", s.Name, authorize,
                ModelHooks.Forbids(security, declarations), routeParams, bodySchema, queryParams.ToImmutableArray(),
                security.Schemes));
        }
        var schemas = new List<Schema>();
        var asked = new RequiredMembers(wire, s.ContainingAssembly);
        for (var i = 0; i < body.Types.Count; i++)
            schemas.Add(ReadSchema(body, body.Types[i], s.ContainingAssembly, asked, publishExisting, reach));
        return new ControllerDoc(
            ops.ToImmutableArray(), schemas.ToImmutableArray(), body.Bodies.ToImmutableArray(),
            body.Overflows.ToImmutableArray(), reach.Unchecked.ToImmutableArray(),
            reach.References.ToImmutableArray());
    }

    // The component id of a body parameter whose type has a validator, else "", which is no id.
    private static string Validated(ITypeSymbol parameter, IAssemblySymbol host)
    {
        var type = parameter.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? ((INamedTypeSymbol)parameter).TypeArguments[0]
            : parameter;
        return type is INamedTypeSymbol named && ValidationGenerator.Enforced(named, host).Count > 0
            ? OpenApiBodySchema.Identity(named)
            : "";
    }

    private static Schema ReadSchema(
        OpenApiBodySchema body, (INamedTypeSymbol Type, int Depth) found, IAssemblySymbol host,
        RequiredMembers asked, bool publishExisting, Reach reach)
    {
        var (t, depth) = found;
        var enforced = ValidationGenerator.Enforced(t, host);
        var (props, containers, refusals) = (new List<SchemaProp>(), new List<string>(), new List<string>());
        var id = OpenApiBodySchema.Identity(t);
        if (body.Bodies.Contains(id) && !ConfiguredMapContainer.Reachable(t, out var buried))
            refusals.Add(Told(buried, t.ContainingAssembly, host));
        foreach (var member in body.Members(t))
        {
            if (body.Name(member) is not { } name) continue;
            var required = HasAttr(member, "Neemle.ApiLite.Validation.RequiredAttribute")
                || asked.Demands(t, member);
            if (member is IPropertySymbol property && ConfiguredMapContainer.Marks(property) is { } shaped)
            {
                var where = Where($"{t.Name}.{name}", member.ContainingAssembly, host);
                if (ConfiguredMapContainer.Alone(shaped, where, out var refusal)
                    && ConfiguredMapContainer.Declarable(shaped, where, out refusal))
                {
                    containers.Add(name);
                    props.Add(new SchemaProp(name, "", required, ConfiguredMapContainer.Split(shaped, false)));
                    continue;
                }

                refusals.Add(Told(refusal, member.ContainingAssembly, host));
            }

            var schema = body.Member(t, name, member, depth);
            var rules = enforced.Where(rule => rule.Member == member.Name).ToList();
            var referenced = OpenApiRuleReach.Referenced(schema).ToList();
            if (rules.All(rule => rule.Kind != ValidationKinds.ValidKind)) reach.Unchecked.AddRange(referenced);
            reach.References.AddRange(referenced.Select(to => (id, to)));
            props.Add(new SchemaProp(
                name, schema, required,
                Keywords: ValidationSchemaKeywords.Render(rules, publishExisting, DocumentVersion)));
        }
        return new Schema(
            id, t.Name, props.ToImmutableArray(), containers.ToImmutableArray(), refusals.ToImmutableArray());
    }

    private static bool IsLibrary(IAssemblySymbol holder, IAssemblySymbol host) =>
        !SymbolEqualityComparer.Default.Equals(holder, host);

    private static string Where(string where, IAssemblySymbol holder, IAssemblySymbol host) =>
        IsLibrary(holder, host) ? where + " (assembly " + holder.Name + ")" : where;

    private static string Told(string refusal, IAssemblySymbol holder, IAssemblySymbol host) =>
        IsLibrary(holder, host) ? refusal.TrimEnd(' ', '.') + "; " + ReferenceRemedy.Text : refusal;

    private static void Refuse(SourceProductionContext spc, Schema[] schemas, HashSet<string> bodies)
    {
        foreach (var s in schemas)
        {
            if (!bodies.Contains(s.Id)) continue;
            foreach (var refusal in s.Refusals)
                spc.ReportDiagnostic(Diagnostic.Create(ConfiguredMapContainerNotDeclarable, null, refusal));
        }
    }

    private static (List<string> Schemas, List<string> Injections) Components(
        Schema[] schemas, Dictionary<string, string> published, string prose, HashSet<string> silent)
    {
        var schemaParts = new List<string>();
        var injectionParts = new List<string>();
        foreach (var s in schemas)
        {
            var props = s.Props.Select(p => Q(p.Name) + ":{" + Stating(
                p.Node?.With(prose) ?? Resolved(p.Schema, published),
                silent.Contains(s.Id) ? "" : p.Keywords) + "}");
            var obj = "\"type\":\"object\",\"properties\":{" + string.Join(",", props) + "}";
            var req = s.Props.Where(p => p.Required).Select(p => Q(p.Name)).ToArray();
            if (req.Length > 0) obj += ",\"required\":[" + string.Join(",", req) + "]";
            schemaParts.Add(Q(published[s.Id]) + ":{" + obj + "}");
            foreach (var container in s.Containers)
                injectionParts.Add(ConfiguredMapContainer.InjectionPoint(published[s.Id], container));
        }
        return (schemaParts, injectionParts);
    }

    // The keywords of the rules are written after the members of the property's schema, each led by a comma; a schema
    // with no member takes them without the first one.
    private static string Stating(string schema, string keywords) =>
        schema.Length == 0 ? keywords.TrimStart(',') : schema + keywords;

    private static Dictionary<string, string> PublishedNames(Schema[] schemas, HashSet<string> bodies)
    {
        var simple = schemas.ToDictionary(s => s.Id, s => s.Name);
        var taken = new HashSet<string>(simple.Values);
        var given = new HashSet<string>();
        var published = new Dictionary<string, string>();
        var ordinal = System.StringComparer.Ordinal;
        var ordered = simple.Keys.Where(bodies.Contains).OrderBy(id => id, ordinal)
            .Concat(simple.Keys.Except(bodies).OrderBy(id => id, ordinal));
        foreach (var id in ordered)
        {
            var name = simple[id];
            if (!given.Add(name))
            {
                var number = 2;
                while (!taken.Add(simple[id] + "_" + number)) number++;
                name = simple[id] + "_" + number;
            }
            published[id] = name;
        }
        return published;
    }

    private static string Resolved(string schema, Dictionary<string, string> published) =>
        string.Concat(schema.Split('\u0001').Select((part, i) => i % 2 == 0 ? part : published[part]));

    private static Op Under(Op op, string path)
    {
        var names = RouteTokenReader.Names(path).ToArray();
        return op with
        {
            RouteParams = op.RouteParams.Select((p, i) => i < names.Length ? p with { Name = names[i] } : p)
                .ToImmutableArray(),
        };
    }

    private static void Emit(SourceProductionContext spc, ImmutableArray<ControllerDoc> controllers, string asmToken, string prose)
    {
        var ops = controllers.SelectMany(c => c.Ops).ToArray();
        var schemas = controllers.SelectMany(c => c.Schemas).GroupBy(s => s.Id)
            .Select(g => g.First() with { Refusals = g.SelectMany(s => s.Refusals).Distinct().ToImmutableArray() })
            .ToArray();
        var bodies = new HashSet<string>(controllers.SelectMany(c => c.Bodies));
        var published = PublishedNames(schemas, bodies);

        var pathParts = new List<string>();
        foreach (var item in OpenApiPathKey.Group(ops, o => o.Route, o => o.Verb, Under))
        {
            var verbParts = new List<string>();
            foreach (var o in item.Operations)
            {
                var fields = new List<string>
                {
                    "\"operationId\":" + Q(o.OperationId),
                    "\"tags\":[" + Q(o.Tag) + "]",
                };
                var ps = new List<string>();
                foreach (var rp in o.RouteParams)
                    ps.Add("{\"name\":" + Q(rp.Name) + ",\"in\":\"path\""
                        + ApiParams.DescriptionJson(rp.Doc)
                        + ",\"required\":true,\"schema\":{\"type\":" + Q(rp.Type)
                        + ApiParams.SchemaKeywordsJson(rp.Doc) + "}}");
                foreach (var qp in o.QueryParams)
                {
                    var keywords = ApiParams.SchemaKeywordsJson(qp.Doc, qp.Binds);
                    var schema = qp.IsArray
                        ? "{\"type\":\"array\",\"items\":{\"type\":" + Q(qp.Type) + keywords + "}}"
                        : "{\"type\":" + Q(qp.Type) + keywords + "}";
                    ps.Add("{\"name\":" + Q(qp.Name) + ",\"in\":\"query\""
                        + ApiParams.DescriptionJson(qp.Doc)
                        + ",\"required\":" + (qp.Required ? "true" : "false") + ",\"schema\":" + schema + "}");
                }
                if (ps.Count > 0) fields.Add("\"parameters\":[" + string.Join(",", ps) + "]");
                if (o.Auth) fields.Add("\"security\":" + Marker(o.Schemes));
                if (o.BodySchema is not null)
                    fields.Add("\"requestBody\":{\"required\":true,\"content\":{\"application/json\":{\"schema\":{"
                        + Resolved(o.BodySchema, published) + "}}}}");
                fields.Add(Responses(o));
                verbParts.Add(Q(o.Verb) + ":{" + string.Join(",", fields) + "}");
            }
            pathParts.Add(Q(item.Key) + ":{" + string.Join(",", verbParts) + "}");
        }

        Refuse(spc, schemas, bodies);
        foreach (var text in controllers.SelectMany(c => c.Overflows))
            spc.ReportDiagnostic(Diagnostic.Create(BodyTooDeep, null, text));

        var silent = OpenApiRuleReach.Below(
            controllers.SelectMany(c => c.Unchecked), controllers.SelectMany(c => c.References));
        var (schemaParts, injectionParts) = Components(schemas, published, prose, silent);

        var code = CsEmit.Document(CsEmit.GeneratedNamespace).Class(asmToken + "OpenApi").Public().Static()
            .Field(Cs.Type<string>(), "Paths").Public().Const().Initialize(Cs.Literal(string.Join(",", pathParts))).End()
            .Field(Cs.Type<string>(), "Schemas").Public().Const().Initialize(Cs.Literal(string.Join(",", schemaParts))).End()
            .Field(Cs.Type<string>(), "ConfiguredMaps").Public().Const().Initialize(Cs.Literal(string.Join(",", injectionParts))).End()
            .End().Render();
        spc.AddSource("ApiLite.OpenApi.g.cs", code);
    }

    private static string Responses(Op op)
    {
        var responses = new List<string> { Response("200", "OK") };
        if (op.Auth) responses.Add(Response("401", McpToolGenerator.UnauthorizedText));
        if (op.Forbids) responses.Add(Response("403", McpToolGenerator.ForbiddenText));
        return "\"responses\":{" + string.Join(",", responses) + "}";
    }

    private static string Response(string status, string description) =>
        Q(status) + ":{\"description\":" + Q(description) + "}";

    private static string OapiType(ITypeSymbol t)
    {
        return McpEnvelopeSchema.Unwrap(t).Target.SpecialType switch
        {
            SpecialType.System_Int32 or SpecialType.System_Int64 => "integer",
            SpecialType.System_Boolean => "boolean",
            SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_Decimal => "number",
            _ => "string",
        };
    }

    private static bool HasAttr(ISymbol s, string name) =>
        s.GetAttributes().Any(a => a.ClassName() == name);


    private static string Marker(string? schemes) => schemes is null
        ? SecurityMarker.Sentinel
        : SecurityMarker.ListPrefix + Escaped(schemes) + SecurityMarker.ListSuffix;

    private static string Q(string s) => "\"" + Escaped(s) + "\"";

    private static string Escaped(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static readonly DiagnosticDescriptor ConfiguredMapContainerNotDeclarable = new(
        "APILITE017", "A property carries [McpConfiguredMap] where no configured-map container can be declared",
        "{0}",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor BodyTooDeep = new(
        "APILITE066", "A request body type nests too deep",
        "{0}",
        "ApiLite", DiagnosticSeverity.Error, true);

    private sealed record ControllerDoc(
        EquatableArray<Op> Ops, EquatableArray<Schema> Schemas, EquatableArray<string> Bodies,
        EquatableArray<string> Overflows, EquatableArray<string> Unchecked,
        EquatableArray<(string From, string To)> References);

    // What the walk of one controller learns about how its components are reached.
    private sealed record Reach(List<string> Unchecked, List<(string From, string To)> References);
    private sealed record Op(
        string Verb, string Route, string OperationId, string Tag, bool Auth, bool Forbids,
        EquatableArray<RouteParam> RouteParams, string? BodySchema, EquatableArray<QueryParam> QueryParams,
        string? Schemes);
    private sealed record RouteParam(string Name, ApiParamDoc? Doc, string Type);
    private sealed record QueryParam(
        string Name, string Type, bool IsArray, bool Required, ApiParamDoc? Doc, string Binds);
    private sealed record Schema(
        string Id, string Name, EquatableArray<SchemaProp> Props, EquatableArray<string> Containers,
        EquatableArray<string> Refusals);
    private sealed record SchemaProp(
        string Name, string Schema, bool Required, ConfiguredMapContainer.Parts? Node = null, string Keywords = "");
}
