using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Neemle.JsonLite.Emit;
using Xunit;

namespace Neemle.ApiLite.Tests;

// BodyGraph.Types is the codec roots and the MCP body shapes plus every source-declared type they reach. Each way of
// reaching a type has its own test below. Types is a SUPERSET of the json.lite codec plan: it holds what the plan never
// registers (an MCP shape, a base type, the type of an ignored member), so the relation to the plan is CONTAINMENT,
// asserted here, and equality is asserted on the codec-root subset alone (BodyGraphTests, APIL-41). The plan is read
// through JsonLiteEmitter.Plan(...).RegisteredTypes, the same call the codec generator makes.
[Trait("Layer", "Unit")]
public sealed class BodyGraphReachabilityTests
{
    private const string Header = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        """;

    private sealed record Built(
        CSharpCompilation Compilation, BodyGraph.Result Graph, ImmutableArray<ITypeSymbol> Roots);

    private static Built Build(string source, params (string Key, string Value)[] properties) =>
        Build(source, GeneratorCompileHarness.PlatformReferences(), default, properties);

    private static Built Build(
        string source, IEnumerable<MetadataReference> references, CancellationToken cancellation,
        params (string Key, string Value)[] properties)
    {
        // A walk that does not end must fail its test, not hang the run: every graph is built under a deadline.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var compilation = GeneratorCompileHarness.Compile("Reach", Header + source, references);
        var options = Options(properties).GlobalOptions;
        var bindings = ApiLiteBindings.From(options);
        var rootAttributes = JsonCodecGenerator.RootAttributesOf(options);
        return new Built(
            compilation,
            BodyGraph.Of(
                compilation, bindings, rootAttributes, cancellation.CanBeCanceled ? cancellation : deadline.Token),
            JsonCodecGenerator.Roots(compilation, bindings, rootAttributes, default));
    }

    private static BuildProperties Options(IEnumerable<(string Key, string Value)> properties) =>
        new(properties.ToDictionary(p => "build_property." + p.Key, p => p.Value));

    private static string[] Names(IEnumerable<ISymbol> types) => [.. types.Select(t => t.ToDisplayString())];

    // One REST action takes Root as its body, so Root is the one codec root and the corpus declares what it reaches.
    private static string Rest(string declarations) => $$"""
        namespace Wire
        {
            [ApiController("reach")]
            public sealed class ReachController
            {
                [Post("")]
                public Task<Outcome<int>> Go(Root body) => throw new NotImplementedException();
            }

            {{declarations}}
        }
        """;

    // The emitter options the codec generator plans with for the default build properties: the emitter defaults, this
    // package's adapters and the WireIgnore attribute. AgreesWithTheGeneratedRegistrations pins that they are the same.
    private static readonly JsonLiteEmitOptions PlanOptions = new()
    {
        Adapters = JsonLiteEmitOptions.Default.Adapters.SetItems(JsonCodecGenerator.Adapters),
        IgnoreAttributes = JsonLiteEmitOptions.Default.IgnoreAttributes.Add(JsonCodecGenerator.WireIgnoreAttribute),
    };

    private static ImmutableArray<string> Registered(Built built) =>
        JsonLiteEmitter.Plan(built.Compilation, built.Roots, PlanOptions, default).RegisteredTypes;

    // A display name without its global:: prefixes and generic argument lists, each list kept as its arity, so
    // Wire.Payload<global::System.Guid> in the plan and Wire.Payload<T> for the definition meet at Wire.Payload`1.
    private static string Key(string display)
    {
        var text = new StringBuilder();
        var depth = 0;
        var arity = 0;
        foreach (var c in display.Replace("global::", ""))
        {
            if (c == '<' && depth++ == 0) arity = 1;
            else if (c == '>' && --depth == 0) text.Append('`').Append(arity);
            else if (c == ',' && depth == 1) arity++;
            else if (depth == 0 && c != '?') text.Append(c);
        }
        return text.ToString();
    }

    private static IEnumerable<INamedTypeSymbol> DeclaredTypes(INamespaceOrTypeSymbol container) =>
        container.GetTypeMembers().SelectMany(t => DeclaredTypes(t).Prepend(t))
            .Concat(container.GetMembers().OfType<INamespaceSymbol>().SelectMany(DeclaredTypes));

    // What the codec plan registers for these roots among the types this compilation declares, as keys.
    private static string[] PlanSourceTypes(Built built)
    {
        var declared = DeclaredTypes(built.Compilation.Assembly.GlobalNamespace).Select(t => Key(t.ToDisplayString()))
            .ToHashSet(StringComparer.Ordinal);
        return [.. Registered(built).Select(Key).Where(declared.Contains).Distinct().Order(StringComparer.Ordinal)];
    }

    private static string[] TypeKeys(Built built) =>
        [.. built.Graph.Types.Select(t => Key(t.ToDisplayString())).Order(StringComparer.Ordinal)];

    [Fact(DisplayName = "a public instance property type is reached, a private or static one is not")]
    public void A_public_instance_property_type_is_reached()
    {
        var built = Build(Rest("""
            public sealed class Root
            {
                public Child? Kid { get; set; }
                private Hidden? Secret { get; set; }
                public static Shared? Common { get; set; }
            }
            public sealed class Child { public string? Name { get; set; } }
            public sealed class Hidden { public string? A { get; set; } }
            public sealed class Shared { public string? B { get; set; } }
            """));

        Assert.Equal(["Wire.Child", "Wire.Root"], Names(built.Graph.Types));
        Assert.Equal(["Wire.Root"], Names(built.Graph.CodecRoots));
    }

    [Fact(DisplayName = "a base type is reached, with the property types it declares, a closed generic base too")]
    public void A_base_type_is_reached_with_its_property_types()
    {
        var built = Build(Rest("""
            public class Base { public Inherited? Held { get; set; } }
            public sealed class Root : Base { public Other? Generic { get; set; } }
            public sealed class Inherited { public string? A { get; set; } }

            public class Holder<T> { public T? Value { get; set; } }
            public sealed class Other : Holder<Carried> { }
            public sealed class Carried { public string? C { get; set; } }
            """));

        Assert.Equal(
            ["Wire.Base", "Wire.Carried", "Wire.Holder<T>", "Wire.Inherited", "Wire.Other", "Wire.Root"],
            Names(built.Graph.Types));
        Assert.Equal(["Wire.Root"], Names(built.Graph.CodecRoots));
    }

    [Fact(DisplayName = "the element type of an array and of a collection is reached")]
    public void An_element_type_is_reached()
    {
        var built = Build(Rest("""
            public sealed class Root
            {
                public Item[]? Many { get; set; }
                public List<Row>? Rows { get; set; }
                public IReadOnlyList<Cell>? Cells { get; set; }
                public IEnumerable<Dot>? Dots { get; set; }
            }
            public sealed class Item { public string? A { get; set; } }
            public sealed class Row { public string? B { get; set; } }
            public sealed class Cell { public string? C { get; set; } }
            public sealed class Dot { public string? D { get; set; } }
            """));

        Assert.Equal(["Wire.Cell", "Wire.Dot", "Wire.Item", "Wire.Root", "Wire.Row"], Names(built.Graph.Types));
    }

    [Fact(DisplayName = "the value type of a Dictionary, an IDictionary and an IReadOnlyDictionary is reached")]
    public void A_dictionary_value_type_is_reached()
    {
        var built = Build(Rest("""
            public sealed class Root
            {
                public Dictionary<string, Val>? Map { get; set; }
                public IDictionary<string, Lot>? Lots { get; set; }
                public IReadOnlyDictionary<string, Bit>? Bits { get; set; }
            }
            public sealed class Val { public string? A { get; set; } }
            public sealed class Lot { public string? B { get; set; } }
            public sealed class Bit { public string? C { get; set; } }
            """));

        Assert.Equal(["Wire.Bit", "Wire.Lot", "Wire.Root", "Wire.Val"], Names(built.Graph.Types));
    }

    [Fact(DisplayName = "the underlying type of a Nullable<T> member is reached")]
    public void A_nullable_underlying_type_is_reached()
    {
        var built = Build(Rest("""
            public sealed class Root { public Slip? Pinned { get; set; } public Kind? Mode { get; set; } }
            public readonly record struct Slip(string S);
            public enum Kind { One, Two }
            """));

        Assert.Equal(["Wire.Kind", "Wire.Root", "Wire.Slip"], Names(built.Graph.Types));
    }

    [Fact(DisplayName = "the underlying type of an Optional<T> member is reached, and so is that of another adapter")]
    public void An_optional_underlying_type_is_reached()
    {
        var built = Build(Rest("""
            public sealed class Root
            {
                public Optional<Wrapped> Opt { get; set; }
                public Clearable<Stamp> Clear { get; set; }
            }
            public sealed class Wrapped { public string? A { get; set; } }
            public readonly record struct Stamp(int Tick);
            """));

        Assert.Equal(["Wire.Root", "Wire.Stamp", "Wire.Wrapped"], Names(built.Graph.Types));
    }

    [Fact(DisplayName = "a type argument of a closed generic is reached, of a source generic and of a referenced one")]
    public void A_type_argument_of_a_closed_generic_is_reached_and_the_referenced_generic_is_not()
    {
        var library = GeneratorCompileHarness.Compile("Library", """
            namespace Lib { public sealed class Box<T> { public T? Value { get; set; } } }
            """, GeneratorCompileHarness.PlatformReferences());
        var built = Build(
            Rest("""
                public sealed class Root
                {
                    public Payload<Boxed>? Mine { get; set; }
                    public Lib.Box<Shelved>? Theirs { get; set; }
                    public Outer<Nested>.Inner? Within { get; set; }
                }
                public sealed record Payload<T>(T Value);
                public sealed class Outer<T> { public sealed class Inner { public T? Value { get; set; } } }
                public sealed class Nested { public string? C { get; set; } }
                public sealed class Boxed { public string? A { get; set; } }
                public sealed class Shelved { public string? B { get; set; } }
                """),
            [.. GeneratorCompileHarness.PlatformReferences(), library.ToMetadataReference()],
            default);

        Assert.Equal(
            ["Wire.Boxed", "Wire.Nested", "Wire.Outer<T>.Inner", "Wire.Payload<T>", "Wire.Root", "Wire.Shelved"],
            Names(built.Graph.Types));
        Assert.Contains("Wire.Shelved", PlanSourceTypes(built));
        Assert.Contains("Wire.Nested", PlanSourceTypes(built));
        Assert.Empty(PlanSourceTypes(built).Except(TypeKeys(built)));
    }

    [Fact(DisplayName = "a type that holds itself, directly, in a collection or through another type, is reached "
                        + "once and the walk ends")]
    public void A_cycle_is_walked_once()
    {
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var built = Build(
            Rest("""
                public sealed class Root { public Tree? Top { get; set; } public Ping? Start { get; set; } }
                public sealed class Tree { public Tree? Parent { get; set; } public List<Tree>? Kids { get; set; } }
                public sealed class Ping { public Pong? Next { get; set; } }
                public sealed class Pong { public Ping? Back { get; set; } }
                """),
            GeneratorCompileHarness.PlatformReferences(), guard.Token);

        Assert.False(guard.IsCancellationRequested);
        Assert.Equal(["Wire.Ping", "Wire.Pong", "Wire.Root", "Wire.Tree"], Names(built.Graph.Types));
    }

    private const string Foreign = """
        namespace Lib
        {
            public sealed class Foreign { public Inner? Held { get; set; } }
            public sealed class Inner { public string? A { get; set; } }
        }
        """;

    [Fact(DisplayName = "a type declared in source of another compilation or in a framework assembly is a stop node: "
                        + "neither returned nor walked")]
    public void A_type_with_no_declaration_in_this_source_is_a_stop_node()
    {
        var library = GeneratorCompileHarness.Compile(
            "Library", Foreign, GeneratorCompileHarness.PlatformReferences(), uniqueName: true);
        var built = Build(
            Rest("""
                public sealed class Root { public Lib.Foreign? Theirs { get; set; } public Uri? Link { get; set; } }
                """),
            [.. GeneratorCompileHarness.PlatformReferences(), library.ToMetadataReference()],
            default);
        var theirs = built.Compilation.GetTypeByMetadataName("Lib.Foreign")!;

        Assert.NotEmpty(theirs.DeclaringSyntaxReferences);
        Assert.Equal(["Wire.Root"], Names(built.Graph.Types));
    }

    private const string McpShape = """
        namespace Wire
        {
            public sealed record Held(string Label);
            public sealed record Pick(string Name, Held? Held, IReadOnlyList<Part>? Parts);
            public sealed record Part(string Tag, Deep? Deep);
            public sealed record Deep(string Note);

            public sealed class Tools
            {
                [McpTool("pick.make")]
                public Task<Outcome<int>> Make(Pick pick) => throw new NotImplementedException();
            }
        }
        """;

    [Fact(DisplayName = "MCP-only compilation: the types an [McpTool] shape reaches are in Types, in no codec subset")]
    public void An_mcp_only_shape_reaches_its_types_outside_every_codec_subset()
    {
        var built = Build(McpShape);

        Assert.Equal(["Wire.Deep", "Wire.Held", "Wire.Part", "Wire.Pick"], Names(built.Graph.Types));
        Assert.Empty(built.Graph.CodecRoots);
        Assert.Empty(built.Roots);
        Assert.Empty(PlanSourceTypes(built));
    }

    [Fact(DisplayName = "the type argument of a closed generic [McpTool] shape is reached")]
    public void The_type_argument_of_a_generic_mcp_shape_is_reached()
    {
        var built = Build("""
            namespace Wire
            {
                public sealed record Wrapper<T>(T Value);
                public sealed record Item(string Label);

                public sealed class Tools
                {
                    [McpTool("wrap.make")]
                    public Task<Outcome<int>> Make(Wrapper<Item> body) => throw new NotImplementedException();
                }
            }
            """);

        Assert.Equal(["Wire.Item", "Wire.Wrapper<T>"], Names(built.Graph.Types));
        Assert.Empty(built.Graph.CodecRoots);
    }

    private const string Bound = """
        namespace Alt
        {
            public readonly record struct Answer<T>(T? Value, OutcomeError? Error);
        }

        namespace Wire
        {
            public sealed record Doc(Detail? Inner);
            public sealed record Detail(string Text);
            public sealed record Note(Memo? Inner);
            public sealed record Memo(string Text);

            [ApiController("docs")]
            public sealed class DocsController
            {
                [Get("doc")]
                public Task<Alt.Answer<Doc>> Read() => throw new NotImplementedException();

                [Get("note")]
                public Task<Outcome<Note>> ReadNote() => throw new NotImplementedException();
            }
        }
        """;

    [Fact(DisplayName = "with non-default ApiLiteOutcome and ApiLiteMcpToolSpec the reachable set follows the bound "
                        + "Outcome type")]
    public void The_reachable_set_follows_the_bound_outcome_type()
    {
        var bound = Build(Bound + McpShape, ("ApiLiteOutcome", "Alt.Answer<T>"), ("ApiLiteMcpToolSpec", "Alt.Spec"));
        var unbound = Build(Bound + McpShape);

        Assert.Equal(
            ["Wire.Deep", "Wire.Detail", "Wire.Doc", "Wire.Held", "Wire.Part", "Wire.Pick"], Names(bound.Graph.Types));
        Assert.Equal(
            ["Wire.Deep", "Wire.Held", "Wire.Memo", "Wire.Note", "Wire.Part", "Wire.Pick"], Names(unbound.Graph.Types));
        Assert.Equal(["Wire.Doc"], Names(bound.Graph.CodecRoots));
        Assert.Equal(["Wire.Note"], Names(unbound.Graph.CodecRoots));
    }

    private const string Everything = """
        namespace Wire
        {
            [ApiController("all")]
            public sealed class AllController
            {
                [Post("")]
                public Task<Outcome<Echo>> Go(Root body) => throw new NotImplementedException();
            }

            public class Base { public Inherited? Held { get; set; } }
            public sealed class Root : Base
            {
                public Child? Kid { get; set; }
                public Item[]? Many { get; set; }
                public List<Row>? Rows { get; set; }
                public Dictionary<string, Val>? Map { get; set; }
                public Slip? Pinned { get; set; }
                public Optional<Wrapped> Opt { get; set; }
                public Payload<Boxed>? Mine { get; set; }
                public Kind Mode { get; set; }
                public Tree? Top { get; set; }
                [System.Text.Json.Serialization.JsonIgnore] public Skipped? Left { get; set; }
            }
            public sealed class Echo { public Tail? Last { get; set; } }
            public sealed class Inherited { public string? A { get; set; } }
            public sealed class Child { public string? A { get; set; } }
            public sealed class Item { public string? A { get; set; } }
            public sealed class Row { public string? A { get; set; } }
            public sealed class Val { public string? A { get; set; } }
            public readonly record struct Slip(string S);
            public sealed class Wrapped { public string? A { get; set; } }
            public sealed record Payload<T>(T Value);
            public sealed class Boxed { public string? A { get; set; } }
            public enum Kind { One, Two }
            public sealed class Tree { public Tree? Parent { get; set; } public List<Tree>? Kids { get; set; } }
            public sealed class Skipped { public string? A { get; set; } }
            public sealed class Tail { public string? A { get; set; } }

            public sealed record Pick(string Name, Held? Held);
            public sealed record Held(string Label);
            public sealed class Tools
            {
                [McpTool("pick.make")]
                public Task<Outcome<int>> Make(Pick pick) => throw new NotImplementedException();
            }
        }
        """;

    [Fact(DisplayName = "CONTAINMENT: every source type the json.lite codec plan registers is in Types, "
                        + "and Types is a SUPERSET of it")]
    public void Types_is_a_superset_of_the_codec_plan_and_contains_every_registered_source_type()
    {
        var built = Build(Everything);
        var plan = PlanSourceTypes(built);
        var types = TypeKeys(built);

        foreach (var expected in new[]
                 {
                     "Wire.Root", "Wire.Echo", "Wire.Tail", "Wire.Inherited", "Wire.Child", "Wire.Item", "Wire.Row",
                     "Wire.Val", "Wire.Slip", "Wire.Wrapped", "Wire.Payload`1", "Wire.Boxed", "Wire.Kind", "Wire.Tree",
                 })
            Assert.Contains(expected, plan);
        Assert.Empty(plan.Except(types));

        // The superset: an MCP shape and what it reaches, a base type and the type of an ignored member are in Types
        // and are no codec-plan type.
        string[] beyond = ["Wire.Base", "Wire.Held", "Wire.Pick", "Wire.Skipped"];
        Assert.Equal(beyond, types.Except(plan).Order(StringComparer.Ordinal));
        Assert.DoesNotContain("Wire.Base", plan);
    }

    [Fact(DisplayName = "the plan options this file uses register exactly what the generated codec registers")]
    public void The_plan_options_agree_with_the_generated_registrations()
    {
        var built = Build(Everything);
        var outcome = GeneratorCompileHarness.Run(built.Compilation, new JsonCodecGenerator());
        var emitted = Regex.Matches(
                GeneratorCompileHarness.Flat(outcome.Text(JsonCodecGenerator.HintName)),
                @"JsonCodec<(?<type>.+?)>\s*\.\s*Register")
            .Select(m => m.Groups["type"].Value)
            .Order(StringComparer.Ordinal);

        Assert.NotEmpty(Registered(built));
        Assert.Equal(Registered(built).ToArray(), emitted.ToArray());
    }

    private const string WireIgnored = """
        namespace Wire
        {
            [ApiController("ignored")]
            public sealed class IgnoredController
            {
                [Post("")]
                public Task<Outcome<int>> Go(Root body) => throw new NotImplementedException();
            }

            public sealed class Root
            {
                public Kept? Visible { get; set; }
                [WireIgnore] public Dropped? Hidden { get; set; }
            }
            public sealed class Kept { public string? A { get; set; } }
            public sealed class Dropped { public string? B { get; set; } }
        }
        """;

    [Fact(DisplayName = "the plan options register what the generated codec registers for a [WireIgnore] member: "
                        + "the ignored member's type is no plan type, so the walk's extra type is a superset fact")]
    public void The_plan_options_carry_the_WireIgnore_attribute()
    {
        var built = Build(WireIgnored);
        var outcome = GeneratorCompileHarness.Run(built.Compilation, new JsonCodecGenerator());
        var emitted = Regex.Matches(
                GeneratorCompileHarness.Flat(outcome.Text(JsonCodecGenerator.HintName)),
                @"JsonCodec<(?<type>.+?)>\s*\.\s*Register")
            .Select(m => m.Groups["type"].Value)
            .Order(StringComparer.Ordinal);

        Assert.Contains("global::Wire.Kept", emitted);
        Assert.DoesNotContain("global::Wire.Dropped", emitted);
        Assert.Equal(emitted.ToArray(), Registered(built).ToArray());
        Assert.Equal(["Wire.Dropped", "Wire.Kept", "Wire.Root"], Names(built.Graph.Types));
    }
}
