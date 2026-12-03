using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The body graph names every type the ApiLite artifacts read: the codec roots (what JsonCodecGenerator.Roots returns) and
// the MCP body shapes (which the codec never roots). It is a superset of the codec plan, so the one equality assertion is
// on the codec-root subset; the shapes are checked for membership, and a configured-only root is checked both ways.
[Trait("Layer", "Unit")]
public sealed class BodyGraphTests
{
    private const string Header = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        """;

    private sealed record Built(CSharpCompilation Compilation, BodyGraph.Result Graph, ImmutableArray<ITypeSymbol> Roots);

    private static Built Build(string source, params (string Key, string Value)[] properties) =>
        Build(source, GeneratorCompileHarness.PlatformReferences(), properties);

    private static Built Build(
        string source, IEnumerable<MetadataReference> references, params (string Key, string Value)[] properties)
    {
        // A walk that does not end must fail its test, not hang the run: every graph is built under a deadline.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var compilation = GeneratorCompileHarness.Compile("Graph", Header + source, references);
        var options = new BuildProperties(properties.ToDictionary(p => "build_property." + p.Key, p => p.Value)).GlobalOptions;
        var bindings = ApiLiteBindings.From(options);
        var rootAttributes = JsonCodecGenerator.RootAttributesOf(options);
        return new Built(
            compilation,
            BodyGraph.Of(compilation, bindings, rootAttributes, deadline.Token),
            JsonCodecGenerator.Roots(compilation, bindings, rootAttributes, default));
    }

    private static string[] Names(IEnumerable<ISymbol> types) => [.. types.Select(t => t.ToDisplayString())];

    // The codec roots the way a manifest wants them: a nullable struct as its struct, a closed generic as its definition,
    // only what this compilation declares. Written here from that wording, not from the code under test.
    private static string[] Projected(Built built) =>
    [
        .. built.Roots
            .Select(t => t is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } n
                ? n.TypeArguments[0] : t)
            .OfType<INamedTypeSymbol>()
            .Select(t => t.OriginalDefinition)
            .Where(t => t.Locations.Any(l => l.IsInSource) && t.ContainingAssembly.Name == built.Compilation.AssemblyName)
            .Select(t => t.ToDisplayString())
            .Distinct()
            .Order(StringComparer.Ordinal),
    ];

    private const string Plain = """
        [assembly: Neemle.JsonLite.JsonLiteRoot(typeof(Wire.Named))]

        namespace Wire
        {
            public sealed record Body(string A);
            public sealed record Row(int B);
            public sealed record Named(string C);
            [McpEnvelope] public sealed record Envelope(string D);
            public sealed record Unreached(string E);

            [ApiController("plain")]
            public sealed class PlainController
            {
                [Post("")]
                public Task<Outcome<Row>> Create(Body body) => throw new NotImplementedException();
            }
        }
        """;

    private const string Corpus = """
        [assembly: Neemle.JsonLite.JsonLiteRoot(typeof(Wire.Named))]

        namespace Wire
        {
            public sealed record Body(string A);
            public sealed record Row(int B);
            public sealed record Named(string C);
            [McpEnvelope] public sealed record Envelope(string D);
            public sealed record Payload<T>(T Value);
            public readonly record struct Slip(string S);
            public sealed record Slot(string Id);
            public sealed record Who(string Name);
            public sealed record Token(string Id);
            public sealed record Link(string Target);
            public sealed class Outer { public sealed record Inner(string F); }
            public sealed record Marked(string G);

            [ApiController("corpus")]
            public sealed class CorpusController
            {
                [Post("generic")]
                public Task<Outcome<Row>> Generic(Payload<Guid> payload) => throw new NotImplementedException();

                [Post("slip")]
                public Task<Outcome<Row>> Nullable(Slip? slip) => throw new NotImplementedException();

                [Post("nested")]
                public Task<Outcome<Outer.Inner>> Nested(Body body) => throw new NotImplementedException();

                [Post("link")]
                public Task<Outcome<DateTimeOffset>> Referenced(Uri link) => throw new NotImplementedException();

                [Get("{slot}/peek")]
                public Task<Outcome<int>> Peek(
                    Slot slot, [CurrentUser] Who who, [CurrentPat] Token pat, Microsoft.AspNetCore.Http.HttpContext ctx, string? q)
                    => throw new NotImplementedException();
            }
        }
        """;

    [Fact(DisplayName = "the codec-root subset of the graph is exactly what JsonCodecGenerator.Roots returns")]
    public void The_codec_root_subset_equals_the_codec_generators_roots()
    {
        var built = Build(Plain);

        Assert.Equal(["Wire.Body", "Wire.Envelope", "Wire.Named", "Wire.Row"], Names(built.Roots));
        Assert.True(Enumerable.SequenceEqual(
            built.Roots, built.Graph.CodecRoots.Cast<ITypeSymbol>(), SymbolEqualityComparer.Default));
    }

    [Fact(DisplayName = "the codec-root subset is those roots as definitions: a nullable struct as the struct, a closed generic as its definition, no type of a referenced assembly")]
    public void The_codec_root_subset_is_the_roots_as_definitions_declared_here()
    {
        var built = Build(Corpus);

        Assert.Contains("Wire.Payload<System.Guid>", Names(built.Roots));
        Assert.Contains("Wire.Slip?", Names(built.Roots));
        Assert.Contains("System.Uri", Names(built.Roots));
        Assert.Equal(Projected(built), Names(built.Graph.CodecRoots));
        Assert.Contains("Wire.Payload<T>", Names(built.Graph.CodecRoots));
        Assert.Contains("Wire.Slip", Names(built.Graph.CodecRoots));
    }

    [Fact(DisplayName = "a REST body, an Outcome<T> value, an [McpEnvelope] type and an assembly-level [JsonLiteRoot] are in the graph")]
    public void Every_codec_root_kind_is_in_the_graph()
    {
        var types = Names(Build(Plain).Graph.Types);

        foreach (var expected in new[] { "Wire.Body", "Wire.Row", "Wire.Envelope", "Wire.Named" })
            Assert.Contains(expected, types);
        Assert.DoesNotContain("Wire.Unreached", types);
    }

    [Fact(DisplayName = "a nullable struct body is in the graph as the struct")]
    public void A_nullable_struct_body_is_the_struct()
    {
        var types = Names(Build(Corpus).Graph.Types);

        Assert.Contains("Wire.Slip", types);
        Assert.DoesNotContain(types, t => t.StartsWith("System.Nullable", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a closed generic is returned as its definition, once")]
    public void A_closed_generic_is_its_definition()
    {
        var types = Names(Build(Corpus).Graph.Types);

        Assert.Single(types, t => t == "Wire.Payload<T>");
        Assert.DoesNotContain("Wire.Payload<System.Guid>", types);
    }

    [Fact(DisplayName = "a type that has no declaration in this compilation's source is never in the graph, though the codec plan roots it")]
    public void A_referenced_assembly_type_is_excluded()
    {
        var built = Build(Corpus);

        Assert.Contains("System.Uri", Names(built.Roots));
        Assert.Contains("System.DateTimeOffset", Names(built.Roots));
        foreach (var type in built.Graph.Types)
        {
            Assert.NotEmpty(type.DeclaringSyntaxReferences);
            Assert.Equal(built.Compilation.AssemblyName, type.ContainingAssembly.Name);
        }
    }

    [Fact(DisplayName = "every type of the graph has a metadata name that resolves to it, nested and generic types included")]
    public void Every_type_has_the_metadata_name_that_resolves_to_it()
    {
        var built = Build(Corpus);
        var byName = built.Graph.Types.ToDictionary(BodyGraph.MetadataName, t => t, StringComparer.Ordinal);

        Assert.Contains("Wire.Outer+Inner", byName.Keys);
        Assert.Contains("Wire.Payload`1", byName.Keys);
        foreach (var (name, type) in byName)
            Assert.Same(type, built.Compilation.GetTypeByMetadataName(name));
    }

    [Fact(DisplayName = "a route token, a query kind, [CurrentUser], [CurrentPat] and HttpContext parameter is not a body, so its type is not in the graph")]
    public void A_route_query_or_current_parameter_is_not_a_body()
    {
        var types = Names(Build(Corpus).Graph.Types);

        foreach (var notABody in new[] { "Wire.Slot", "Wire.Who", "Wire.Token" })
            Assert.DoesNotContain(notABody, types);
    }

    private const string PredicateCorpus = """
        namespace Wire
        {
            public sealed record Body(string A);
            public readonly record struct Slip(string S);
            public sealed record Slot(string Id);
            public sealed record Who(string Name);
            public sealed record Token(string Id);

            [ApiController("shapes")]
            public sealed class ShapesController
            {
                [Get("{slot}/route")]
                public Task<Outcome<int>> Route(Slot slot) => throw new NotImplementedException();

                [Get("{id}/guid")]
                public Task<Outcome<int>> RouteGuid(Guid id) => throw new NotImplementedException();

                [Get("query")]
                public Task<Outcome<int>> Kinds(
                    string? s, string t, int i, int? ni, long l, double d, float f, decimal m, bool b, DateTime at, Guid g, Guid? ng,
                    DateOnly o, IReadOnlyList<string> many)
                    => throw new NotImplementedException();

                [Get("user")]
                public Task<Outcome<int>> User([CurrentUser] Who who) => throw new NotImplementedException();

                [Get("pat")]
                public Task<Outcome<int>> Pat([CurrentPat] Token pat) => throw new NotImplementedException();

                [Get("pat-nullable")]
                public Task<Outcome<int>> PatNullable([CurrentPat] Token? pat) => throw new NotImplementedException();

                [Get("ctx")]
                public Task<Outcome<int>> Ctx(Microsoft.AspNetCore.Http.HttpContext ctx) => throw new NotImplementedException();

                [Post("body")]
                public Task<Outcome<int>> Whole(Body body) => throw new NotImplementedException();

                [Post("slip")]
                public Task<Outcome<int>> NullableBody(Slip? slip) => throw new NotImplementedException();

                [Post("list")]
                public Task<Outcome<int>> ListBody(List<Body> many) => throw new NotImplementedException();

                [Post("{id}/mixed")]
                public Task<Outcome<int>> Mixed(Guid id, Body body, string? q, [CurrentUser] Who who) => throw new NotImplementedException();
            }
        }
        """;

    // The classification ReadController carried inline before the body-parameter predicate was shared, copied here as it was.
    private static string Classified(IParameterSymbol p, ISet<string> tokens)
    {
        bool Has(string attribute) => p.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == attribute);
        if (Has("Neemle.ApiLite.CurrentUserAttribute")) return "current";
        if (Has("Neemle.ApiLite.CurrentPatAttribute")) return "pat";
        if (p.Type.ToDisplayString() == "Microsoft.AspNetCore.Http.HttpContext") return "ctx";
        if (tokens.Contains(p.Name)) return "route";
        if (ApiGenerator.QueryTypeOf(p.Type) is not null) return "query";
        return "body";
    }

    [Fact(DisplayName = "ReadController and the body graph classify a parameter alike: the old inline classification, ReadController and IsBodyParameter agree over route, every query kind, [CurrentUser], [CurrentPat], HttpContext, body and nullable-struct body")]
    public void ReadController_and_IsBodyParameter_agree_with_the_old_classification()
    {
        var built = Build(PredicateCorpus);
        var controller = built.Compilation.GetTypeByMetadataName("Wire.ShapesController")!;
        var read = ApiGenerator.ReadController(controller);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var parameters = 0;

        foreach (var (method, _, _, _, tokens) in ApiGenerator.VerbActions(controller))
        {
            var action = read.Actions.Single(a => a.Name == method.Name);
            Assert.Equal(method.Parameters.Length, action.Params.Length);
            for (var i = 0; i < method.Parameters.Length; i++)
            {
                var parameter = method.Parameters[i];
                var old = Classified(parameter, tokens);
                var label = method.Name + "." + parameter.Name;

                Assert.True(old == action.Params[i].Kind, $"{label}: the old classification says {old}, ReadController {action.Params[i].Kind}");
                Assert.True(
                    (old == "body") == ApiGenerator.IsBodyParameter(parameter, tokens),
                    $"{label}: the old classification says {old}, IsBodyParameter disagrees");
                seen.Add(old);
                parameters++;
            }
        }

        Assert.Equal(["body", "ctx", "current", "pat", "query", "route"], seen.Order(StringComparer.Ordinal));
        Assert.Equal(27, parameters);
        Assert.Contains("Wire.Body", Names(built.Graph.CodecRoots));
        Assert.Contains("Wire.Slip", Names(built.Graph.CodecRoots));
        Assert.DoesNotContain("Wire.Slot", Names(built.Graph.Types));
    }

    private const string McpOnly = """
        namespace Wire
        {
            public sealed record Row(int A);
            public sealed record Pick(string Name, int? Size);
            public sealed record Part(string Label, double Weight);
            public sealed record Parts(string Title, IReadOnlyList<Part>? Items);
            public sealed record Leaf(string Tag);
            public sealed record Branch(string Name, IReadOnlyList<Leaf>? Leaves);
            public sealed record Plain(string Z);

            public sealed class Tools
            {
                [McpTool("pick.make")]
                public Task<Outcome<Row>> Make(Pick pick, [CurrentUser] Guid caller) => throw new NotImplementedException();

                [McpTool("parts.set")]
                public Task<Outcome<Row>> Set(IReadOnlyList<Branch>? branches, string title, Guid id) => throw new NotImplementedException();

                [McpTool("parts.nest")]
                public Task<Outcome<Row>> Nest(Parts parts, DateTime at) => throw new NotImplementedException();

                public Task<Outcome<Row>> NotATool(Plain plain) => throw new NotImplementedException();
            }
        }
        """;

    [Fact(DisplayName = "an [McpTool] positional body shape is in the graph though it is no REST body and no codec root")]
    public void An_mcp_only_shape_is_in_the_graph_but_not_in_the_codec_roots()
    {
        var built = Build(McpOnly);

        Assert.Contains("Wire.Pick", Names(built.Graph.McpShapes));
        Assert.Contains("Wire.Pick", Names(built.Graph.Types));
        Assert.DoesNotContain("Wire.Pick", Names(built.Graph.CodecRoots));
        Assert.DoesNotContain("Wire.Pick", Names(built.Roots));
        Assert.Equal(Projected(built), Names(built.Graph.CodecRoots));
    }

    [Fact(DisplayName = "the element of a body-shape set is a shape, and so is the element of a set one shape holds; a scalar, [CurrentUser] or a method that is no tool is none")]
    public void The_element_of_a_shape_set_is_a_shape()
    {
        var built = Build(McpOnly);

        Assert.Equal(
            ["Wire.Branch", "Wire.Leaf", "Wire.Part", "Wire.Parts", "Wire.Pick"],
            Names(built.Graph.McpShapes));
        Assert.DoesNotContain("Wire.Plain", Names(built.Graph.Types));
        Assert.Equal(Names(built.Graph.McpShapes), Names(built.Graph.Types));
    }

    private const string ConfiguredOnly = """
        namespace Roots
        {
            public sealed class MarkAttribute : Attribute { }
            [Mark] public sealed record CarriesMark(string F);
            public sealed record Unmarked(string G);
        }
        """;

    [Fact(DisplayName = "a type that carries a JsonLiteRootAttributes attribute is a codec root with no controller, and with the property unset it is in neither set")]
    public void A_configured_only_root_is_in_the_graph_only_while_the_property_names_its_attribute()
    {
        var configured = Build(ConfiguredOnly, ("JsonLiteRootAttributes", "Roots.MarkAttribute"));
        var unset = Build(ConfiguredOnly);

        Assert.Equal(["Roots.CarriesMark"], Names(configured.Graph.CodecRoots));
        Assert.Equal(["Roots.CarriesMark"], Names(configured.Graph.Types));
        Assert.Empty(unset.Graph.CodecRoots);
        Assert.Empty(unset.Graph.Types);
        Assert.Equal(Projected(configured), Names(configured.Graph.CodecRoots));
    }

    private const string BoundOutcome = """
        namespace Bound
        {
            public readonly record struct Answer<T>(T? Value, OutcomeError? Error);
            public sealed record Doc(string Name);
            public sealed record Note(string Text);

            [ApiController("docs")]
            public sealed class DocsController
            {
                [Get("doc")]
                public Task<Answer<Doc>> Read() => throw new NotImplementedException();

                [Get("note")]
                public Task<Outcome<Note>> ReadNote() => throw new NotImplementedException();
            }
        }
        """;

    [Fact(DisplayName = "the T of the BOUND outcome type is a codec root: with ApiLiteOutcome set the roots follow the bound type, by default they follow Outcome<T>")]
    public void The_roots_follow_the_bound_outcome_type()
    {
        var bound = Build(BoundOutcome, ("ApiLiteOutcome", "Bound.Answer<T>"));
        var unbound = Build(BoundOutcome);

        Assert.Equal(["Bound.Doc"], Names(bound.Graph.CodecRoots));
        Assert.Equal(["Bound.Note"], Names(unbound.Graph.CodecRoots));
        Assert.Equal(Projected(bound), Names(bound.Graph.CodecRoots));
        Assert.Equal(Projected(unbound), Names(unbound.Graph.CodecRoots));
    }

    [Fact(DisplayName = "the root attributes are read from JsonLiteRootAttributes, split on ; and , and trimmed, and none when the property is absent or blank")]
    public void The_root_attributes_helper_reads_the_property()
    {
        static ImmutableArray<string> Read(params (string, string)[] p) =>
            JsonCodecGenerator.RootAttributesOf(
                new BuildProperties(p.ToDictionary(x => "build_property." + x.Item1, x => x.Item2)).GlobalOptions);

        Assert.Empty(Read());
        Assert.Empty(Read(("JsonLiteRootAttributes", " ; ,")));
        Assert.Equal(["A.One", "B.Two", "C"], Read(("JsonLiteRootAttributes", " A.One;B.Two , C ")).ToArray());
        Assert.Empty(Read(("JsonLiteIgnoreAttributes", "A.One")));
    }

    private const string Foreign = """
        namespace Lib
        {
            public sealed record Foreign(string A);
        }
        """;

    private const string UsesForeign = """
        namespace Wire
        {
            [ApiController("foreign")]
            public sealed class ForeignController
            {
                [Post("")]
                public Task<Outcome<Lib.Foreign>> Echo(Lib.Foreign body) => throw new NotImplementedException();
            }
        }
        """;

    [Fact(DisplayName = "a type declared in source of ANOTHER compilation (a project reference) is excluded though it has a syntax tree")]
    public void A_type_from_a_referenced_compilation_is_excluded()
    {
        var library = GeneratorCompileHarness.Compile(
            "Library", Header + Foreign, GeneratorCompileHarness.PlatformReferences(), uniqueName: true);
        var built = Build(UsesForeign, [.. GeneratorCompileHarness.PlatformReferences(), library.ToMetadataReference()]);
        var foreign = built.Compilation.GetTypeByMetadataName("Lib.Foreign")!;

        Assert.Contains("Lib.Foreign", Names(built.Roots));
        Assert.NotEmpty(foreign.DeclaringSyntaxReferences);
        Assert.Empty(built.Graph.CodecRoots);
        Assert.Empty(built.Graph.Types);
    }

    private const string Expanding = """
        namespace Wire
        {
            public sealed record Node<T>(string Name, IReadOnlyList<Node<List<T>>>? Children);

            public sealed class Tools
            {
                [McpTool("node.set")]
                public Task<Outcome<int>> Set(Node<int> node) => throw new NotImplementedException();
            }
        }
        """;

    [Fact(DisplayName = "a generic shape that nests itself with a growing type argument ends, as its definition")]
    public void An_expanding_generic_shape_ends_as_its_definition()
    {
        var built = Build(Expanding);

        Assert.Equal(["Wire.Node<T>"], Names(built.Graph.McpShapes));
    }

    private const string Refused = """
        namespace Alt
        {
            public readonly record struct Num<T>(T Value);
        }

        namespace Wire
        {
            public sealed class Tools
            {
                [McpTool("num.set")]
                public Task<Outcome<int>> Set(Alt.Num<long> n) => throw new NotImplementedException();
            }
        }
        """;

    [Fact(DisplayName = "a parameter the tool wrapper refuses is no body shape, though its type has a positional constructor")]
    public void A_refused_parameter_is_no_shape()
    {
        var built = Build(Refused, ("ApiLiteStrictNumeric", "Alt.Num<T>"));

        Assert.Empty(built.Graph.McpShapes);
    }

    [Fact(DisplayName = "the metadata name of a type in a namespace named like a keyword is the name a compilation resolves, without the escape")]
    public void A_keyword_namespace_has_an_unescaped_metadata_name()
    {
        var built = Build("""
            namespace @event { [McpEnvelope] public sealed record Payload(string S); }
            """);
        var type = Assert.Single(built.Graph.Types);

        Assert.Equal("event.Payload", BodyGraph.MetadataName(type));
        Assert.Same(type, built.Compilation.GetTypeByMetadataName("event.Payload"));
    }
}
