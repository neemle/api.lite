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

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var standDown = context.Flag();
        var controllers = context.SyntaxProvider
            .ForAttributeWithMetadataName("Neemle.ApiLite.ApiControllerAttribute",
                static (n, _) => n is ClassDeclarationSyntax,
                static (ctx, _) => (ClassDeclarationSyntax)ctx.TargetNode)
            .ReadNodesUnlessStoodDown(standDown, context.CompilationProvider, static (c, node, cancellation) =>
                c.ReadDeclared<INamedTypeSymbol, ControllerDoc>(node, cancellation, Read))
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

    private static ControllerDoc Read(INamedTypeSymbol s)
    {
        var classAuth = HasAttr(s, "Neemle.ApiLite.AuthorizeAttribute");
        var (optIn, globalPrefix, ctrlPrefix) = ApiGenerator.ReadRoutePrefix(s);
        var ops = new List<Op>();
        var schemas = new List<Schema>();

        foreach (var m in s.GetMembers().OfType<IMethodSymbol>())
        foreach (var a in m.GetAttributes())
        {
            var verb = a.ClassName() switch
            {
                "Neemle.ApiLite.GetAttribute" => "get",
                "Neemle.ApiLite.PostAttribute" => "post",
                "Neemle.ApiLite.PutAttribute" => "put",
                "Neemle.ApiLite.DeleteAttribute" => "delete",
                _ => null,
            };
            if (verb is null || a.ConstructorArguments.Length == 0) continue;
            var rawRoute = a.ConstructorArguments[0].Value as string ?? "/";
            var route = optIn ? ApiGenerator.CombineRoute(globalPrefix, ctrlPrefix, rawRoute) : rawRoute;
            var tokens = RouteTokenReader.Names(route).ToImmutableArray();
            var auth = classAuth || HasAttr(m, "Neemle.ApiLite.AuthorizeAttribute")
                || HasAttr(m, "Neemle.ApiLite.RequirePermissionAttribute")
                || m.Parameters.Any(p => HasAttr(p, "Neemle.ApiLite.CurrentUserAttribute"));

            string? bodySchema = null;
            var queryParams = new List<QueryParam>();
            var routeDocs = new Dictionary<string, ApiParamDoc>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var p in m.Parameters)
            {
                var role = ParameterRoles.Of(p, tokens);
                if (role is ParameterRole.Current or ParameterRole.Pat or ParameterRole.Context or ParameterRole.Token) continue;
                if (role == ParameterRole.Route)
                {
                    if (ApiParams.Read(p) is { } routeDoc) routeDocs[p.Name] = routeDoc;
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
                        doc));
                    continue;
                }
                if (bodySchema is null && IsAnyJson(p.Type))
                {
                    bodySchema = "";
                    continue;
                }
                if (bodySchema is null && p.Type is INamedTypeSymbol bt)
                {
                    bodySchema = bt.Name;
                    if (!schemas.Any(x => x.Name == bt.Name)) schemas.Add(ReadSchema(bt, s.ContainingAssembly));
                }
            }
            var routeParams = tokens
                .Select(t => new RouteParam(t, routeDocs.TryGetValue(t, out var d) ? d : null))
                .ToImmutableArray();
            ops.Add(new Op(verb, route, $"{s.Name}_{m.Name}", s.Name, auth, routeParams, bodySchema, queryParams.ToImmutableArray()));
        }
        return new ControllerDoc(ops.ToImmutableArray(), schemas.ToImmutableArray());
    }

    private static Schema ReadSchema(INamedTypeSymbol t, IAssemblySymbol host)
    {
        var props = new List<SchemaProp>();
        var containers = new List<string>();
        var refusals = new List<string>();
        var library = !SymbolEqualityComparer.Default.Equals(t.ContainingAssembly, host);
        var assembly = library ? " (assembly " + t.ContainingAssembly.Name + ")" : "";
        string Told(string refusal) => library ? refusal.TrimEnd(' ', '.') + "; " + ReferenceRemedy.Text : refusal;
        if (!ConfiguredMapContainer.Reachable(t, out var buried)) refusals.Add(Told(buried));
        foreach (var p in t.GetMembers().OfType<IPropertySymbol>())
        {
            if (!WireMembers.IsRequestMember(p)) continue;
            var name = Casing.Camel(p.Name);
            var required = HasAttr(p, "Neemle.ApiLite.Validation.RequiredAttribute");
            if (ConfiguredMapContainer.Marks(p) is not { } shaped)
            {
                props.Add(new SchemaProp(name, OapiType(p.Type), required));
                continue;
            }
            var where = $"{t.Name}.{name}{assembly}";
            if (!ConfiguredMapContainer.Alone(shaped, where, out var collision))
            {
                refusals.Add(Told(collision));
                continue;
            }
            if (!ConfiguredMapContainer.Declarable(shaped, where, out var refusal))
            {
                refusals.Add(Told(refusal));
                continue;
            }
            containers.Add(name);
            props.Add(new SchemaProp(
                name, OapiType(p.Type), required,
                ConfiguredMapContainer.Split(shaped, false)));
        }
        return new Schema(t.Name, props.ToImmutableArray(), containers.ToImmutableArray(), refusals.ToImmutableArray());
    }

    private static void Emit(SourceProductionContext spc, ImmutableArray<ControllerDoc> controllers, string asmToken, string prose)
    {
        var ops = controllers.SelectMany(c => c.Ops).ToArray();
        var schemas = controllers.SelectMany(c => c.Schemas).GroupBy(s => s.Name).Select(g => g.First()).ToArray();

        var pathParts = new List<string>();
        foreach (var byRoute in ops.GroupBy(o => o.Route))
        {
            var verbParts = new List<string>();
            foreach (var o in byRoute)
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
                        + ",\"required\":true,\"schema\":{\"type\":\"string\""
                        + ApiParams.SchemaKeywordsJson(rp.Doc) + "}}");
                foreach (var qp in o.QueryParams)
                {
                    var keywords = ApiParams.SchemaKeywordsJson(qp.Doc);
                    var schema = qp.IsArray
                        ? "{\"type\":\"array\",\"items\":{\"type\":" + Q(qp.Type) + keywords + "}}"
                        : "{\"type\":" + Q(qp.Type) + keywords + "}";
                    ps.Add("{\"name\":" + Q(qp.Name) + ",\"in\":\"query\""
                        + ApiParams.DescriptionJson(qp.Doc)
                        + ",\"required\":" + (qp.Required ? "true" : "false") + ",\"schema\":" + schema + "}");
                }
                if (ps.Count > 0) fields.Add("\"parameters\":[" + string.Join(",", ps) + "]");
                if (o.Auth) fields.Add("\"security\":[{\"bearer\":[]}]");
                if (o.BodySchema is { Length: 0 })
                    fields.Add("\"requestBody\":{\"required\":true,\"content\":{\"application/json\":{\"schema\":{}}}}");
                else if (o.BodySchema is not null)
                    fields.Add("\"requestBody\":{\"required\":true,\"content\":{\"application/json\":{\"schema\":{\"$ref\":\"#/components/schemas/" + o.BodySchema + "\"}}}}");
                fields.Add("\"responses\":{\"200\":{\"description\":\"OK\"}}");
                verbParts.Add(Q(o.Verb) + ":{" + string.Join(",", fields) + "}");
            }
            pathParts.Add(Q(byRoute.Key) + ":{" + string.Join(",", verbParts) + "}");
        }

        foreach (var refusal in schemas.SelectMany(s => s.Refusals))
            spc.ReportDiagnostic(Diagnostic.Create(ConfiguredMapContainerNotDeclarable, null, refusal));

        var schemaParts = new List<string>();
        var injectionParts = new List<string>();
        foreach (var s in schemas)
        {
            var props = s.Props.Select(p => Q(p.Name) + ":{" + (p.Node?.With(prose) ?? (p.Type.Length == 0 ? "" : "\"type\":" + Q(p.Type))) + "}");
            var obj = "\"type\":\"object\",\"properties\":{" + string.Join(",", props) + "}";
            var req = s.Props.Where(p => p.Required).Select(p => Q(p.Name)).ToArray();
            if (req.Length > 0) obj += ",\"required\":[" + string.Join(",", req) + "]";
            schemaParts.Add(Q(s.Name) + ":{" + obj + "}");
            foreach (var container in s.Containers)
                injectionParts.Add(ConfiguredMapContainer.InjectionPoint(s.Name, container));
        }

        var code = CsEmit.Document(CsEmit.GeneratedNamespace).Class(asmToken + "OpenApi").Public().Static()
            .Field(Cs.Type<string>(), "Paths").Public().Const().Initialize(Cs.Literal(string.Join(",", pathParts))).End()
            .Field(Cs.Type<string>(), "Schemas").Public().Const().Initialize(Cs.Literal(string.Join(",", schemaParts))).End()
            .Field(Cs.Type<string>(), "ConfiguredMaps").Public().Const().Initialize(Cs.Literal(string.Join(",", injectionParts))).End()
            .End().Render();
        spc.AddSource("ApiLite.OpenApi.g.cs", code);
    }

    // A JsonLiteValue carries any JSON, so its schema is the empty one.
    private static bool IsAnyJson(ITypeSymbol t) =>
        t.OriginalDefinition.ToDisplayString() == McpToolGenerator.JsonLiteValueType;

    private static string OapiType(ITypeSymbol t)
    {
        if (IsAnyJson(t)) return "";
        var u = t;
        if (t is INamedTypeSymbol nt && nt.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T)
            u = nt.TypeArguments[0];
        return u.SpecialType switch
        {
            SpecialType.System_Int32 or SpecialType.System_Int64 => "integer",
            SpecialType.System_Boolean => "boolean",
            SpecialType.System_Double or SpecialType.System_Single or SpecialType.System_Decimal => "number",
            _ => "string",
        };
    }

    private static bool HasAttr(ISymbol s, string name) =>
        s.GetAttributes().Any(a => a.ClassName() == name);


    private static string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static readonly DiagnosticDescriptor ConfiguredMapContainerNotDeclarable = new(
        "APILITE017", "A property carries [McpConfiguredMap] where no configured-map container can be declared",
        "{0}",
        "ApiLite", DiagnosticSeverity.Error, true);

    private sealed record ControllerDoc(EquatableArray<Op> Ops, EquatableArray<Schema> Schemas);
    private sealed record Op(string Verb, string Route, string OperationId, string Tag, bool Auth, EquatableArray<RouteParam> RouteParams, string? BodySchema, EquatableArray<QueryParam> QueryParams);
    private sealed record RouteParam(string Name, ApiParamDoc? Doc);
    private sealed record QueryParam(string Name, string Type, bool IsArray, bool Required, ApiParamDoc? Doc);
    private sealed record Schema(string Name, EquatableArray<SchemaProp> Props, EquatableArray<string> Containers, EquatableArray<string> Refusals);
    private sealed record SchemaProp(string Name, string Type, bool Required, ConfiguredMapContainer.Parts? Node = null);
}
