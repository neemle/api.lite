using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public class McpStrictSetBinderTests
{
    private static readonly Guid Caller = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TokenId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid First = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid Second = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");

    [Fact(DisplayName = "a set of Guids is published as an array that does NOT accept one bare string")]
    public void A_guid_set_is_published_strict()
    {
        var entry = Catalogue(Emit(Fixture()));

        Assert.Contains("new(\"mentions\", \"array\", false, null, false, null),", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a set of STRINGS still publishes accepts-bare-string, so the existing contract is untouched")]
    public void A_string_set_keeps_its_bare_string_reading()
    {
        var entry = Catalogue(Emit(Fixture()));

        Assert.Contains("new(\"labels\", \"array\", false, null, true, null)", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the two set kinds bind through two different helpers, so neither reads the other's shape")]
    public void Each_set_kind_binds_through_its_own_helper()
    {
        var body = Wrapper(Emit(Fixture()), "ThingUpdateTool");

        Assert.Contains(
            "global::Neemle.ApiLite.McpArgs.TryGuidSetIgnoringUnreadable(__a, \"mentions\", out var",
            body, StringComparison.Ordinal);
        Assert.Contains("global::Neemle.ApiLite.McpArgs.TryStrSet(__a, \"labels\", out var", body, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "global::Neemle.ApiLite.McpArgs.TryStrSet(__a, \"mentions\"", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a set whose element has no DECLARED member list fails the build BY NAME instead of "
                        + "falling through")]
    public void A_set_of_records_is_refused_naming_its_element()
    {
        var reported = Only(Diagnostics(Fixture(mentions: "IReadOnlyList<Bag>? nodes")), "APILITE007");

        Assert.Contains("nodes", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("StrictSetFixture.Bag", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("DESERIALIZING", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("positional constructor", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a set of ints is refused by the same named diagnostic — the vocabulary is stated, not guessed")]
    public void A_set_of_a_scalar_with_no_set_reading_is_refused_by_name()
    {
        var reported = Only(Diagnostics(Fixture(mentions: "List<int>? counts")), "APILITE007");

        Assert.Contains("counts", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("int", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("string or Guid", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a set inside a BODY SHAPE is refused by element too, not silently dropped")]
    public void A_set_of_records_inside_a_body_shape_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(patch: "IReadOnlyList<Bag> Nodes")), "APILITE007");

        Assert.Contains("Nodes", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("DESERIALIZING", reported.GetMessage(), StringComparison.Ordinal);
    }


    [Fact(DisplayName = "a NON-NULLABLE set is still published OPTIONAL, so a REQUIRED array cannot be declared through one")]
    public void A_set_can_never_be_published_required()
    {
        var entry = Catalogue(Emit(Fixture(mentions: "IReadOnlyList<Guid> mentions")));

        Assert.Contains("new(\"mentions\", \"array\", false, null, false, null),", entry, StringComparison.Ordinal);
        Assert.DoesNotContain("new(\"mentions\", \"array\", true,", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a RECURSIVE record element is BOUND through a named shape, not refused")]
    public void A_recursive_record_element_is_bound_through_a_named_shape()
    {
        var generated = Emit(Fixture(mentions: "IReadOnlyList<Tree>? nodes"));

        Assert.Contains(
            Compact("global::Neemle.ApiLite.McpArgs.TryShapeSet<global::StrictSetFixture.Tree>(__a, \"nodes\", "
            + "__McpShape_StrictSetFixture_Tree, out var"),
            Compact(Wrapper(generated, "ThingUpdateTool")), StringComparison.Ordinal);
        Assert.Contains(
            Compact("__path + \".children\", __McpShape_StrictSetFixture_Tree, out var"),
            Compact(generated), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an array of UUIDs reaches the action as every UUID it named, in order")]
    public void A_guid_set_reaches_the_action()
    {
        Assert.Equal($"{First},{Second}", Mentions(Ok($$"""{"mentions":["{{First}}","{{Second}}"]}""")));
    }

    [Fact(DisplayName = "an entry that is not a UUID is IGNORED, as the set reader states")]
    public void A_non_uuid_entry_is_ignored_not_refused()
    {
        Assert.Equal($"{First}", Mentions(Ok($$"""{"mentions":["{{First}}","not-a-uuid",7,null]}""")));
    }

    [Fact(DisplayName = "an EMPTY array binds to an empty set, which is not the same answer as omitting it")]
    public void An_empty_array_is_an_empty_set()
    {
        Assert.Equal("(none)", Mentions(Ok("""{"mentions":[]}""")));
        Assert.Equal("(absent)", Mentions(Ok("{}")));
        Assert.Equal("(absent)", Mentions(Ok("""{"mentions":null}""")));
    }

    [Fact(DisplayName = "a bare string is REFUSED by the binder, never widened into a one-element set")]
    public void A_bare_string_is_refused()
    {
        var refusal = Error($$"""{"mentions":"{{First}}"}""");

        Assert.Contains("mentions", refusal, StringComparison.Ordinal);
        Assert.Contains("array of UUIDs", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("Thing not found or access denied", refusal, StringComparison.Ordinal);
    }


    private static string Mentions(string seen)
    {
        const string marker = "mentions=";
        var start = seen.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"the action reported no mentions at all: {seen}");
        return seen[(start + marker.Length)..];
    }

    private static string Ok(string argumentsJson)
    {
        var wire = Call(argumentsJson);
        using var doc = JsonDocument.Parse(wire);
        var result = doc.RootElement.GetProperty("result");
        Assert.False(result.TryGetProperty("isError", out _), $"expected an OK answer, got: {wire}");
        return result.GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    private static string Error(string argumentsJson)
    {
        var wire = Call(argumentsJson);
        using var doc = JsonDocument.Parse(wire);
        var result = doc.RootElement.GetProperty("result");
        Assert.True(result.TryGetProperty("isError", out var flag) && flag.GetBoolean(),
            $"expected a refusal, got: {wire}");
        return result.GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    private static string Call(string argumentsJson)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        var pat = new Pat { Id = TokenId, UserId = Caller, Name = "the calling token" };
        var host = Activator.CreateInstance(Compiled.Value)!;
        var run = Compiled.Value.GetMethod("Run", BindingFlags.Public | BindingFlags.Instance)!;

        var invoked = run.Invoke(host, ["thing.update", null, pat, "1", Caller, doc.RootElement]);
        Assert.True(invoked is Task<string>,
            "the generated dispatcher did not route 'thing.update' to a wrapper at all");
        return ((Task<string>)invoked!).GetAwaiter().GetResult();
    }

    private static readonly Lazy<Type> Compiled = new(BuildRunnable, isThreadSafe: true);

    private static Type BuildRunnable()
    {
        var (withWrappers, produced, _) = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("StrictSetRunnable", RunnableFixture, GeneratorCompileHarness.ShippedReferences(), uniqueName: false),
            new McpToolGenerator());

        Assert.True(produced.All(d => d.Severity != DiagnosticSeverity.Error),
            "the generator refused this fixture, so nothing below could execute: "
            + string.Join(" | ", produced.Select(d => d.Id + ":" + d.GetMessage())));

        using var image = new MemoryStream();
        var emitted = withWrappers.Emit(image);
        Assert.True(emitted.Success,
            "the fixture and its GENERATED wrapper did not compile together, so the wrapper under test is not "
            + "runnable code: "
            + string.Join(" | ", emitted.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.Id + ":" + d.GetMessage())));

        return Assembly.Load(image.ToArray()).GetType("StrictSetRunnable.FixtureHost")!;
    }

    private const string RunnableFixture = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace StrictSetRunnable
        {
            public sealed class Thing
            {
                public string Seen { get; set; } = "";
            }

            public static class ThingView
            {
                public static string Render(Thing thing) => thing.Seen;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class ThingController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("thing.update",
                    Description = "update one thing",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Update(IReadOnlyList<Guid>? mentions) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing
                    {
                        Seen = "mentions=" + (mentions is null
                            ? "(absent)"
                            : mentions.Count == 0 ? "(none)" : string.Join(",", mentions)),
                    }));
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitTenancy(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpTenancyClass scope, string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    Pat pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;

                public Task<string>? Run(
                    string name, IServiceProvider scope, Pat pat, string id, Guid userId,
                    System.Text.Json.JsonElement arguments) =>
                    GeneratedTool(name, scope, pat, id, userId, arguments);

                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static Arg Req(string n, string? hint = null) => new(n, "string", true, hint);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [Req("id")]),
                };
            }
        }
        """;


    private static string Catalogue(string generated)
    {
        var start = generated.IndexOf("GeneratedCatalogue()", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no generated catalogue was emitted at all:\n{generated}");
        var end = generated.IndexOf("GeneratedOutputSchemas()", start, StringComparison.Ordinal);
        return end < 0 ? generated[start..] : generated[start..end];
    }

    private static string Wrapper(string generated, string method)
    {
        var start = generated.IndexOf($"Task<string> {method}(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{method} was not emitted at all:\n{generated}");
        var end = generated.IndexOf("Task<string> ", start + 1, StringComparison.Ordinal);
        return end < 0 ? generated[start..] : generated[start..end];
    }

    private static Diagnostic Only(Diagnostic[] diagnostics, string id)
    {
        var reported = diagnostics.Where(d => d.Id == id).ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one {id}, got {reported.Count}: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        return reported[0];
    }

    private static string Emit(string source)
    {
        var (diagnostics, generated) = Run(source);
        Assert.True(
            diagnostics.All(d => d.Severity != DiagnosticSeverity.Error),
            "the fixture must emit cleanly before its emitted text means anything: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        return generated;
    }

    private static Diagnostic[] Diagnostics(string source) => Run(source).Diagnostics;

    private static (Diagnostic[] Diagnostics, string Generated) Run(string source) =>
        GeneratorCompileHarness.Generate(Compile(source), "ApiLite.McpTools.g.cs", new McpToolGenerator());

    private static CSharpCompilation Compile(string source) =>
        GeneratorCompileHarness.Compile("StrictSetFixture", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    private static string Fixture(
        string mentions = "IReadOnlyList<Guid>? mentions",
        string patch = "IReadOnlyList<string> Labels") =>
        FixtureTemplate
            .Replace("{MENTIONS}", mentions, StringComparison.Ordinal)
            .Replace("{PATCH}", patch, StringComparison.Ordinal);

    private const string FixtureTemplate = """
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

            public static class McpWire
            {
                public static string ToolError(string id, string message, string? structured = null) => "";
                public static string ToolText(string id, string message, string? structured = null) => "";
                public static string BuildToolErrorEnvelope(OutcomeErrorKind kind, string message) => "";
            }

            public readonly record struct McpToolArgumentSpec(
                string Name, string Type, bool Required, string? Hint, bool AcceptsBareString = false,
                System.Collections.Generic.IReadOnlyList<string>? SatisfiedBy = null);

            public readonly record struct McpToolSpec(
                string Name, string Description, System.Collections.Generic.IReadOnlyList<McpToolArgumentSpec> Args);

            public delegate bool McpShapeReader<T>(object element, string path, out T? value, out string error);

            public static class McpArgs
            {
                public static bool TryStrSet(object a, string name, out List<string>? value, out string error) { value = null; error = ""; return true; }
                public static bool TryGuidSetIgnoringUnreadable(object a, string name, out List<Guid>? value, out string error) { value = null; error = ""; return true; }
                public static bool TryShapeSet<T>(object a, string name, McpShapeReader<T> element, out List<T>? value, out string error) { value = null; error = ""; return true; }
                public static bool TryShapeSetAt<T>(object a, string name, string path, McpShapeReader<T> element, out List<T>? value, out string error) { value = null; error = ""; return true; }
                public static string ShapeMemberUnreadable(string path, string member, string expected) => "";
                public static string? Str(object a, string name) => null;
            }
        }

        namespace StrictSetFixture
        {
            public sealed record Node(string Title);

            public sealed class Bag { public string? Title { get; set; } }

            public sealed record Tree(string Title, System.Collections.Generic.List<Tree> Children);

            public sealed record ThingPatch({PATCH});

            public sealed class Thing
            {
                public Guid Id { get; set; }
            }

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class ThingController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("thing.update",
                    Description = "update one thing",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson))]
                public Task<Neemle.ApiLite.Outcome<Thing>> Update({MENTIONS}, ThingPatch patch) =>
                    Task.FromResult(new Neemle.ApiLite.Outcome<Thing>());
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitTenancy(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpTenancyClass scope, string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    object token, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
                public void Stamp(Guid tenantId, Guid scopeId) { }

                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static Arg Req(string n, string? hint = null) => new(n, "string", true, hint);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [Req("id")]),
                };
            }
        }
        """;
}
