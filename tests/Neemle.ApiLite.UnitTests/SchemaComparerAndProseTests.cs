using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the comparer that tells two schema records apart, the way the map prose is read off
// assembly metadata, and the two names a stamp member takes from a route token.
[Trait("Layer", "Unit")]
public sealed class SchemaComparerAndProseTests
{
    private const string Types = """
        #nullable enable
        public sealed class Addr { }
        public sealed class Box<T> { }
        public sealed class Other { }
        public sealed class Holder
        {
            public Box<Addr?> Annotated = null!;
            public Box<Addr?> AnnotatedToo = null!;
            public Box<Addr> Plain = null!;
        }
        """;

    [Fact(DisplayName = "two records are one when they are the same type spelt with the same annotations, and two "
                        + "when an argument is annotated in one of them")]
    public void Records_are_told_apart_by_annotation()
    {
        var comparer = McpSchemaSymbolComparer.Instance;
        var compilation = GeneratorCompileHarness.Compile(
            "Comparer", Types, GeneratorCompileHarness.PlatformReferences());
        var holder = compilation.GetTypeByMetadataName("Holder")!;
        INamedTypeSymbol Of(string name) =>
            (INamedTypeSymbol)holder.GetMembers(name).OfType<IFieldSymbol>().Single().Type;

        Assert.True(comparer.Equals(Of("Annotated"), Of("AnnotatedToo")));
        Assert.Equal(comparer.GetHashCode(Of("Annotated")), comparer.GetHashCode(Of("AnnotatedToo")));
        Assert.False(comparer.Equals(Of("Annotated"), Of("Plain")));
        Assert.False(comparer.Equals(Of("Plain"), compilation.GetTypeByMetadataName("Other")!));
        Assert.True(comparer.Equals(null, null));
        Assert.False(comparer.Equals(Of("Plain"), null));
        Assert.False(comparer.Equals(null, Of("Plain")));
    }

    [Theory(DisplayName = "a stamp member is the route token with its first letter in capitals, and nothing for an "
                          + "empty token")]
    [InlineData("tenantId", "TenantId")]
    [InlineData("", "")]
    [InlineData("x", "X")]
    public void A_stamp_member_is_the_token_in_capitals(string token, string member)
    {
        var bindings = new ApiLiteBindings { TenantRouteToken = token, ScopeRouteToken = token };

        Assert.Equal(member, bindings.TenantStampMember);
        Assert.Equal(member, bindings.ScopeStampMember);
    }

    private static CSharpCompilationHolder Library(string assemblyAttributes) => new(assemblyAttributes);

    private sealed class CSharpCompilationHolder
    {
        private readonly Microsoft.CodeAnalysis.CSharp.CSharpCompilation compilation;

        public CSharpCompilationHolder(string attributes) => compilation = GeneratorCompileHarness.Compile(
            "Prose_" + Guid.NewGuid().ToString("N"), attributes, GeneratorCompileHarness.PlatformReferences());

        public Compilation Source => compilation;

        public MetadataReference Reference()
        {
            using var stream = new MemoryStream();
            Assert.True(compilation.Emit(stream).Success);
            return MetadataReference.CreateFromImage(stream.ToArray());
        }
    }

    private static string Meta(string key, string value) =>
        $"[assembly: System.Reflection.AssemblyMetadata(\"{key}\", \"{value}\")]\n";

    private static Compilation Consumer(string own, params CSharpCompilationHolder[] references) =>
        GeneratorCompileHarness.Compile(
            "Consumer_" + Guid.NewGuid().ToString("N"), own + "public class K { }",
            [.. GeneratorCompileHarness.PlatformReferences(), .. references.Select(r => r.Reference())]);

    [Fact(DisplayName = "the prose an assembly states for itself wins over every referenced one")]
    public void Own_prose_wins() =>
        Assert.Equal("own", MapProse.Read(
            Consumer(Meta(MapProse.McpKey, "own"), Library(Meta(MapProse.McpKey, "lib"))), MapProse.McpKey));

    [Fact(DisplayName = "one prose stated by the references, however many state it, is the prose; two are not")]
    public void Referenced_prose_must_agree()
    {
        var one = Library(Meta(MapProse.McpKey, "lib"));
        var same = Library(Meta(MapProse.McpKey, "lib"));
        var other = Library(Meta(MapProse.McpKey, "different"));

        Assert.Equal("lib", MapProse.Read(Consumer("", one, same), MapProse.McpKey));
        Assert.Equal(MapProse.Default, MapProse.Read(Consumer("", one, other), MapProse.McpKey));
        Assert.Equal(MapProse.Default, MapProse.Read(Consumer(""), MapProse.McpKey));
    }

    [Fact(DisplayName = "an entry under another key, a blank value, another attribute and an attribute that does not "
                        + "resolve state nothing")]
    public void Only_the_named_entry_with_a_value_counts()
    {
        var wrongKey = Meta(MapProse.OpenApiKey, "openapi");
        var blank = Meta(MapProse.McpKey, "  ");
        var other = "[assembly: System.Reflection.AssemblyTitle(\"t\")]\n";
        var broken = "[assembly: Missing(\"a\", \"b\")]\n";

        Assert.Equal(MapProse.Default, MapProse.Read(Consumer(wrongKey + blank + other + broken), MapProse.McpKey));
        Assert.Equal("openapi", MapProse.Read(Consumer(wrongKey), MapProse.OpenApiKey));
    }

    [Fact(DisplayName = "an AssemblyMetadata attribute written with one argument states nothing and is not read past")]
    public void An_attribute_with_one_argument_states_nothing()
    {
        const string Polyfill = """
            namespace System.Reflection
            {
                [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
                public sealed class AssemblyMetadataAttribute : Attribute
                {
                    public AssemblyMetadataAttribute(string only) { }
                }
            }
            [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.McpMapProse")]

            """;

        Assert.Equal(MapProse.Default, MapProse.Read(Consumer(Polyfill), MapProse.McpKey));
    }

    [Fact(DisplayName = "a blank entry is skipped for a later one that says something")]
    public void A_blank_entry_is_skipped()
    {
        var both = Meta(MapProse.McpKey, " ") + Meta(MapProse.McpKey, "second");

        Assert.Equal("second", MapProse.Read(Consumer(both), MapProse.McpKey));
    }
}
