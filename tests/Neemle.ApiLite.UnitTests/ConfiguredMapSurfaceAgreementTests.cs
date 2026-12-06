using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.IO;
using System.Text.Json;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public sealed class ConfiguredMapSurfaceAgreementTests
{
    private const string Container = "fields";

    public enum Verdict
    {
        Plain,
        Shaped,
        Refused,
    }

    public static TheoryData<string, string, string> Corpus() => new()
    {
        { "a marked map of object is shaped", "marked-object", """[McpConfiguredMap] public IReadOnlyDictionary<string, object?> Fields { get; init; } = null!;""" },
        { "a marked map of string is shaped", "marked-string", """[McpConfiguredMap] public IReadOnlyDictionary<string, string> Fields { get; init; } = null!;""" },
        { "a marked NULLABLE map of string is shaped", "marked-nullable-string", """[McpConfiguredMap] public IReadOnlyDictionary<string, string>? Fields { get; init; }""" },
        { "a marked nullable map is shaped", "marked-nullable", """[McpConfiguredMap] public IReadOnlyDictionary<string, object?>? Fields { get; init; }""" },
        { "a marked ConfiguredFieldMap is shaped", "marked-configured-map", """[McpConfiguredMap] public ConfiguredFieldMap Fields { get; init; } = null!;""" },
        { "a marked NULLABLE ConfiguredFieldMap is shaped", "marked-nullable-configured-map", """[McpConfiguredMap] public ConfiguredFieldMap? Fields { get; init; }""" },
        { "an UNMARKED map spelt with the seam's own container name is plain", "unmarked-fields", """public IReadOnlyDictionary<string, object?> Fields { get; init; } = null!;""" },
        { "an UNMARKED map spelt Bag is plain", "unmarked-bag", """public IReadOnlyDictionary<string, object?> Bag { get; init; } = null!;""" },
        { "an UNMARKED map of object under any name is plain", "unmarked-extra", """public IReadOnlyDictionary<string, object?> Extra { get; init; } = null!;""" },
        { "an UNMARKED map of string is plain", "unmarked-string-map", """public IReadOnlyDictionary<string, string> Fields { get; init; } = null!;""" },
        { "an UNMARKED NULLABLE map is plain", "unmarked-nullable", """public IReadOnlyDictionary<string, object?>? Fields { get; init; }""" },
        { "an UNMARKED string named for the container is plain", "unmarked-scalar", """public string Fields { get; init; } = "";""" },
        { "a marked non-map is refused", "marked-scalar", """[McpConfiguredMap] public string Fields { get; init; } = "";""" },
        { "a marked map of records is refused", "marked-records", """[McpConfiguredMap] public IReadOnlyDictionary<string, Nested> Fields { get; init; } = null!;""" },
        { "a marked container beside [McpSchemaProse] is refused", "collision-prose", """
            [McpConfiguredMap]
            [McpSchemaProse("a second sentence")]
            public IReadOnlyDictionary<string, object?> Fields { get; init; } = null!;
            """ },
        { "a marked container beside [McpSchemaFragment] is refused", "collision-fragment", """
            [McpConfiguredMap]
            [McpSchemaFragment("{\"type\":\"object\"}")]
            public IReadOnlyDictionary<string, object?> Fields { get; init; } = null!;
            """ },
    };

    [Theory(DisplayName = "AGREEMENT: no surface — OpenAPI fragment, MCP outputSchema or MCP inputSchema — publishes the per-scope container for a declaration the single point calls plain")]
    [MemberData(nameof(Corpus))]
    public void No_surface_shapes_anything_the_single_point_calls_plain(string what, string _, string declaration)
    {
        var shaped = Truth(declaration) == Verdict.Shaped;

        Assert.Equal((what, shaped), (what, Mcp(declaration).Publishes));
        Assert.Equal((what, shaped), (what, OpenApi(declaration).Publishes));
        Assert.Equal((what, shaped && ArgumentLegal(declaration)), (what, Argument(declaration).Publishes));
    }

    [Theory(DisplayName = "AGREEMENT: a MARKED declaration the single point refuses is refused by ALL THREE walks — the OpenAPI fragment, the MCP outputSchema and the MCP inputSchema — never by one of them alone")]
    [MemberData(nameof(Corpus))]
    public void A_marked_declaration_is_legal_on_every_surface_or_none(string what, string _, string declaration)
    {
        if (!Marked(declaration)) return;
        var refused = Truth(declaration) == Verdict.Refused;

        Assert.Equal((what, refused), (what, Mcp(declaration).Refuses));
        Assert.Equal((what, refused), (what, OpenApi(declaration).Refuses));
        if (refused) Assert.True(Argument(declaration).Refuses, what);
    }

    [Theory(DisplayName = "ANTI-DRIFT: the three fixtures render ONE declaration, and the single point is asked to confirm it — a corpus row that described two different declarations would fail here before any surface was compared")]
    [MemberData(nameof(Corpus))]
    public void The_argument_fixture_carries_the_same_declaration_the_other_two_do(
        string what, string _, string declaration)
    {
        Assert.Equal((what, Truth(declaration)), (what, TruthOfArgumentMember(declaration)));
    }

    [Fact(DisplayName = "a ConfiguredFieldMap body member is bound through a cast: the generated binding compiles exactly as it does for an IReadOnlyDictionary member")]
    public void A_configured_field_map_member_adds_no_compile_error_to_the_generated_binding()
    {
        static string[] Errors(string declaration)
        {
            var run = GeneratorCompileHarness.Run(CompileFrameworkOnly(ArgumentFixture(declaration)), new McpToolGenerator());
            Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            return run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        }

        var dictionary = Errors("""[McpConfiguredMap] public IReadOnlyDictionary<string, object?>? Fields { get; init; }""");
        var map = Errors("""[McpConfiguredMap] public ConfiguredFieldMap? Fields { get; init; }""");

        Assert.Equal(dictionary, map);
        var generated = GeneratorCompileHarness.Run(
                CompileFrameworkOnly(ArgumentFixture("""[McpConfiguredMap] public ConfiguredFieldMap? Fields { get; init; }""")),
                new McpToolGenerator())
            .Result.Results.SelectMany(r => r.GeneratedSources).Single(s => s.HintName == "ApiLite.McpTools.g.cs")
            .SourceText.ToString();
        Assert.Contains("(global::Neemle.ApiLite.ConfiguredFieldMap?)", generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AGREEMENT is not vacuous: the corpus exercises all three verdicts, and the three surfaces are asked separately")]
    public void The_corpus_exercises_every_verdict()
    {
        var verdicts = Corpus().Select(row => Truth((string)row[2])).ToList();

        Assert.Contains(Verdict.Plain, verdicts);
        Assert.Contains(Verdict.Shaped, verdicts);
        Assert.Contains(Verdict.Refused, verdicts);
    }

    [Fact(DisplayName = "AGREEMENT discriminates: the same declaration with and without the marker is answered differently by ALL THREE walks, so a green row is not a comparison of three constants")]
    public void The_comparison_would_see_a_surface_that_diverged()
    {
        const string plain = """public IReadOnlyDictionary<string, object?>? Fields { get; init; }""";
        const string marked = """[McpConfiguredMap] public IReadOnlyDictionary<string, object?>? Fields { get; init; }""";

        Assert.Equal(Verdict.Plain, Truth(plain));
        Assert.Equal(Verdict.Shaped, Truth(marked));

        Assert.False(Mcp(plain).Publishes);
        Assert.True(Mcp(marked).Publishes);
        Assert.False(OpenApi(plain).Publishes);
        Assert.True(OpenApi(marked).Publishes);
        Assert.False(Argument(plain).Publishes);
        Assert.True(Argument(marked).Publishes);
    }

    [Fact(DisplayName = "AGREEMENT names what it cannot see: surfaces that answer identically are indistinguishable to it however each reached the answer")]
    public void The_comparison_is_about_answers_and_says_so()
    {
        const string marked = """[McpConfiguredMap] public IReadOnlyDictionary<string, object?>? Fields { get; init; }""";

        Assert.Equal(Mcp(marked).Publishes, OpenApi(marked).Publishes);
        Assert.Equal(Mcp(marked).Publishes, Argument(marked).Publishes);
        Assert.Equal(Verdict.Shaped, Truth(marked));
    }

    [Fact(DisplayName = "THE ARGUMENT WALK'S OWN TWO REFUSALS: a marked container that is not nullable, and one that carries [ApiParam], are refused THERE and shaped on the two payload surfaces — the one place the three legitimately differ")]
    public void The_argument_walk_asks_two_questions_the_payload_surfaces_do_not()
    {
        const string notNullable = """[McpConfiguredMap] public IReadOnlyDictionary<string, object?> Fields { get; init; } = null!;""";
        const string described = """
            [McpConfiguredMap]
            [ApiParam("the configured fields")]
            public IReadOnlyDictionary<string, object?>? Fields { get; init; }
            """;

        Assert.Equal(Verdict.Shaped, Truth(notNullable));
        Assert.True(Mcp(notNullable).Publishes);
        Assert.True(OpenApi(notNullable).Publishes);
        Assert.True(Argument(notNullable).Refuses);
        Assert.False(Argument(notNullable).Publishes);

        Assert.Equal(Verdict.Shaped, Truth(described));
        Assert.True(Mcp(described).Publishes);
        Assert.True(OpenApi(described).Publishes);
        Assert.True(Argument(described).Refuses);
        Assert.False(Argument(described).Publishes);
    }



    private static Verdict Truth(string declaration)
    {
        var (type, property) = Symbols(declaration);

        if (ConfiguredMapContainer.Marks(property) is not { } shaped) return Verdict.Plain;
        if (!ConfiguredMapContainer.Alone(shaped, type.Name, out _)) return Verdict.Refused;
        if (!ConfiguredMapContainer.Declarable(shaped, type.Name, out _)) return Verdict.Refused;
        return Verdict.Shaped;
    }

    private static (bool Publishes, bool Refuses) Mcp(string declaration)
    {
        var compilation = Compile(Envelope(declaration));
        var envelope = compilation.GetTypeByMetadataName("AgreementProbe.ProbeEnvelope")!;
        var schema = McpEnvelopeSchema.Build(compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default, envelope, out _);
        if (schema is null) return (false, true);

        var properties = JsonDocument.Parse("{" + schema + "}").RootElement.GetProperty("properties");
        return (properties.TryGetProperty(Container, out var node)
                && Declares(node, MapProse.Default), false);
    }

    private static (bool Publishes, bool Refuses) OpenApi(string declaration)
    {
        var run = GeneratorCompileHarness.Run(Compile(Body(declaration)), new OpenApiGenerator());

        if (run.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error)) return (false, true);

        var generated = run.Text("ApiLite.OpenApi.g.cs");

        var properties = JsonDocument.Parse("{" + Constant(generated, "Schemas") + "}").RootElement
            .GetProperty("Payload").GetProperty("properties");
        var shaped = properties.TryGetProperty(Container, out var node)
                     && Declares(node, MapProse.Default);

        Assert.Equal(shaped, Constant(generated, "ConfiguredMaps").Length > 0);
        return (shaped, false);
    }

    private static (bool Publishes, bool Refuses) Argument(string declaration)
    {
        var (diagnostics, generated) = RunArgumentWalk(ArgumentFixture(declaration));
        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error)) return (false, true);

        var start = generated.IndexOf("GeneratedCatalogue()", StringComparison.Ordinal);
        if (start < 0) return (false, false);
        var end = generated.IndexOf("GeneratedOutputSchemas()", start, StringComparison.Ordinal);
        var catalogue = end < 0 ? generated[start..] : generated[start..end];

        return (Compact(catalogue).Contains(Compact($"new(\"{Container}\", \"object\""), StringComparison.Ordinal)
                && Compact(catalogue).Contains(
                    Compact(ConfiguredMapContainer.ScalarValues.Replace("\"", "\\\"", StringComparison.Ordinal)),
                    StringComparison.Ordinal),
            false);
    }

    private static Verdict TruthOfArgumentMember(string declaration)
    {
        var compilation = CompileFrameworkOnly(ArgumentFixture(declaration));
        var shape = compilation.GetTypeByMetadataName("AgreementProbe.ProbeBody")!;
        var property = shape.GetMembers().OfType<IPropertySymbol>()
            .Single(p => p.Name.Equals(Container, StringComparison.OrdinalIgnoreCase)
                      || p.Name is "Bag" or "Extra");

        if (ConfiguredMapContainer.Marks(property) is not { } shaped) return Verdict.Plain;
        if (!ConfiguredMapContainer.Alone(shaped, shape.Name, out _)) return Verdict.Refused;
        if (!ConfiguredMapContainer.Declarable(shaped, shape.Name, out _)) return Verdict.Refused;
        return Verdict.Shaped;
    }

    private static bool ArgumentLegal(string declaration)
    {
        var (attributes, type, _) = Split(declaration);
        var nullable = type.TrimEnd().EndsWith("?", StringComparison.Ordinal);
        var described = attributes.Any(a => a.StartsWith("ApiParam", StringComparison.Ordinal));
        return nullable && !described;
    }

    private static (IReadOnlyList<string> Attributes, string Type, string Name) Split(string declaration)
    {
        var text = declaration.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        var attributes = new List<string>();
        while (text.StartsWith("[", StringComparison.Ordinal))
        {
            var close = MatchingBracket(text);
            attributes.Add(text[1..close].Trim());
            text = text[(close + 1)..].TrimStart();
        }

        text = text.StartsWith("public ", StringComparison.Ordinal) ? text["public ".Length..].TrimStart() : text;
        var brace = text.IndexOf('{', StringComparison.Ordinal);
        Assert.True(brace > 0, $"a corpus declaration has no property body to split on: {declaration}");
        var head = text[..brace].TrimEnd();
        var space = head.LastIndexOf(' ');
        Assert.True(space > 0, $"a corpus declaration has no type/name boundary: {declaration}");
        return (attributes, head[..space].Trim(), head[(space + 1)..].Trim());
    }

    private static int MatchingBracket(string text)
    {
        var depth = 0;
        var inString = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && inString) { i++; continue; }
            if (text[i] == '"') { inString = !inString; continue; }
            if (inString) continue;
            if (text[i] == '[') depth++;
            else if (text[i] == ']' && --depth == 0) return i;
        }
        Assert.Fail("a corpus declaration opens an attribute list it never closes");
        return -1;
    }

    private static bool Marked(string declaration) =>
        declaration.Contains("[McpConfiguredMap]", StringComparison.Ordinal);

    private static bool Declares(JsonElement node, string prose) =>
        node.TryGetProperty("additionalProperties", out _)
        && node.TryGetProperty("description", out var described)
        && described.GetString() == prose + " " + ConfiguredMapContainer.ScalarValuesSentence;

    private static (INamedTypeSymbol Type, IPropertySymbol Property) Symbols(string declaration)
    {
        var compilation = Compile(Envelope(declaration));
        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + ":" + d.GetMessage()));

        var type = compilation.GetTypeByMetadataName("AgreementProbe.ProbeEnvelope")!;
        var property = type.GetMembers().OfType<IPropertySymbol>()
            .Single(p => p.Name.Equals(Container, StringComparison.OrdinalIgnoreCase)
                      || p.Name is "Bag" or "Extra");
        return (type, property);
    }

    private static string Constant(string generated, string name)
    {
        var marker = $"public const string {name} = \"";
        var start = generated.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var end = generated.IndexOf("\";", start, StringComparison.Ordinal);
        return generated.Substring(start, end - start).Replace("\\\"", "\"").Replace("\\\\", "\\");
    }


    private static string Envelope(string declaration) => $$"""
        using System.Collections.Generic;
        using Neemle.ApiLite;

        namespace AgreementProbe;

        public sealed record Nested(string Only);

        [McpEnvelope]
        public sealed class ProbeEnvelope
        {
            public string Key { get; init; } = "";

            {{declaration}}
        }
        """;

    private static string Body(string declaration) => $$"""
        using System.Collections.Generic;
        using Neemle.ApiLite;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace AgreementProbe;

        public sealed record Nested(string Only);

        [ApiController]
        public class ProbeController
        {
            [Post("things")]
            public System.Threading.Tasks.Task<IResult> Create(Payload body) =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }

        public sealed class Payload
        {
            public string Key { get; init; } = "";

            {{declaration}}
        }
        """;

    private static string ArgumentFixture(string declaration)
    {
        var (attributes, type, name) = Split(declaration);
        var marked = string.Concat(attributes.Select(a => $"[property: {a}] "));
        return ArgumentFixtureTemplate
            .Replace("{MEMBER}", $"{marked}{type} {name}", StringComparison.Ordinal);
    }

    private static (Diagnostic[] Diagnostics, string Generated) RunArgumentWalk(string source) =>
        GeneratorCompileHarness.Generate(CompileFrameworkOnly(source), "ApiLite.McpTools.g.cs", new McpToolGenerator());

    private const string ArgumentFixtureTemplate = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Neemle.ApiLite
        {
            public enum McpTenancyClass { Bound, Resolved, TenantFree }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class McpTenancyAttribute(McpTenancyClass scope) : Attribute
            {
                public McpTenancyClass Scope { get; } = scope;
                public string Kind { get; set; } = "";
                public string IdArg { get; set; } = "";
                public string Reason { get; set; } = "";
            }

            [AttributeUsage(AttributeTargets.Class)]
            public sealed class McpToolHostAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class McpToolAttribute : Attribute
            {
                public McpToolAttribute(string tool) { Tool = tool; }
                public string Tool { get; }
                public string Description { get; set; } = "";
                public string Mask { get; set; } = "";
                public Type? View { get; set; }
                public Type? Serialized { get; set; }
                public string Render { get; set; } = "Render";
                public string Structured { get; set; } = "";
                public string StampFrom { get; set; } = "";
                public string Audit { get; set; } = "";
                public string[] Arguments { get; set; } = new string[0];
            }

            [AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property)]
            public sealed class ApiParamAttribute : Attribute
            {
                public ApiParamAttribute(string description) { Description = description; }
                public ApiParamAttribute() : this("") { }
                public string Description { get; }
            }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class CurrentUserAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class CurrentPatAttribute : Attribute { }
        }

        namespace System.Text.Json.Serialization
        {
            [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
            public sealed class JsonSerializableAttribute : Attribute
            {
                public JsonSerializableAttribute(Type type) { Registered = type; }
                public Type Registered { get; }
            }
        }

        namespace Neemle.ApiLite
        {
            public sealed class Outcome<T> { }

            public enum OutcomeErrorKind { Validation, Forbidden, NotFound, Conflict }

            [AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
            public sealed class McpConfiguredMapAttribute : Attribute { }

            public sealed class ConfiguredFieldMap : System.Collections.Generic.Dictionary<string, object?> { }

            [AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
            public sealed class McpSchemaProseAttribute : Attribute
            {
                public McpSchemaProseAttribute(string prose) { Prose = prose; }
                public string Prose { get; }
            }

            [AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
            public sealed class McpSchemaFragmentAttribute : Attribute
            {
                public McpSchemaFragmentAttribute(string fragment) { Fragment = fragment; }
                public string Fragment { get; }
            }

            public static class McpWire
            {
                public static string ToolError(string id, string message, string? structured = null) => "";
                public static string ToolText(string id, string message, string? structured = null) => "";
                public static string BuildToolErrorEnvelope(OutcomeErrorKind kind, string message) => "";
            }

            public readonly record struct McpToolArgumentSpec(
                string Name, string Type, bool Required, string? Hint, bool AcceptsBareString = false,
                System.Collections.Generic.IReadOnlyList<string>? SatisfiedBy = null,
                bool GroupRequired = false, string? Schema = null);

            public readonly record struct McpToolSpec(
                string Name, string Description, System.Collections.Generic.IReadOnlyList<McpToolArgumentSpec> Args);

            public static class McpArgs
            {
                public static System.Guid? GidN(object a, string name) => null;
                public static string? Str(object a, string name) => null;
                public static int? IntN(object a, string name) => null;
                public static double? DblN(object a, string name) => null;
                public static bool? BoolN(object a, string name) => null;
                public static bool TryScalarMap(
                    object a, string name,
                    out System.Collections.Generic.IReadOnlyDictionary<string, object?>? value, out string error)
                { value = null; error = ""; return true; }
            }
        }

        namespace AgreementProbe
        {
            public sealed record Nested(string Only);

            public sealed class Thing
            {
                public Guid Id { get; set; }
                public Guid TenantId { get; set; }
                public Guid ScopeId { get; set; }
            }

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed record ProbeBody(string? Title, {MEMBER});

            public sealed class ProbeController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("thing.update",
                    Description = "update one thing",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson))]
                public Task<Neemle.ApiLite.Outcome<Thing>> Update(
                    [CurrentUser] Guid userId, Guid id, ProbeBody body) =>
                    Task.FromResult(new Neemle.ApiLite.Outcome<Thing>());
            }

            [McpToolHost]
            public partial class ProbeHost
            {
                public System.Threading.Tasks.Task<string?> AdmitTenancy(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpTenancyClass scope, string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public ProbeHost() { }

                public Task Audit(
                    Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
                public void Stamp(Guid tenantId, Guid scopeId) { }
            }
        }
        """;

    private static CSharpCompilation CompileFrameworkOnly(string source) =>
        GeneratorCompileHarness.Compile("AgreementArgumentProbe", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    private static CSharpCompilation Compile(string source) =>
        GeneratorCompileHarness.Compile("AgreementProbe", source, References);

    private static readonly MetadataReference[] References = GeneratorCompileHarness.LoadedAssemblyReferences();
}
