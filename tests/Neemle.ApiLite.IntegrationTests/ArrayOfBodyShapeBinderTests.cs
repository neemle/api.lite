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

public class ArrayOfBodyShapeBinderTests
{
    private static readonly Guid Caller = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid TokenId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    [Fact(DisplayName = "AC1 an array whose element is a positional record publishes ONE argument, of type array, "
                        + "that does NOT accept a bare string — its members are not arguments of their own")]
    public void An_array_of_body_shapes_publishes_one_array_argument()
    {
        var entry = Catalogue(Emit(Fixture()));

        Assert.Contains("new(\"nodes\", \"array\", false, null, false, null)", entry, StringComparison.Ordinal);
        foreach (var member in new[] { "title", "size", "children" })
            Assert.DoesNotContain($"new(\"{member}\", ", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 the argument binds through the ONE array reading in the runtime library, handed the "
                        + "generated per-shape element reader")]
    public void The_array_binds_through_the_runtime_helper_and_a_generated_element_reader()
    {
        var generated = Emit(Fixture());

        Assert.Contains(
            Compact("global::Neemle.ApiLite.McpArgs.TryShapeSet<global::FxExec.TreeNode>(__a, \"nodes\", "
            + "__McpShape_FxExec_TreeNode, out var"),
            Compact(Wrapper(generated, "ThingImportTool")), StringComparison.Ordinal);

        Assert.Contains("global::Neemle.ApiLite.McpArgs.Str(__el, \"title\")", generated, StringComparison.Ordinal);
        Assert.Contains("global::Neemle.ApiLite.McpArgs.IntN(__el, \"size\")", generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 a RECURSIVE element emits exactly ONE reader, which reaches its own children through "
                        + "the path-carrying half of the same runtime helper")]
    public void A_recursive_element_emits_one_reader_that_calls_itself()
    {
        var generated = Emit(Fixture());

        Assert.Equal(1, Occurrences(generated, "private static bool __McpShape_FxExec_TreeNode("));
        Assert.Contains(
            Compact("global::Neemle.ApiLite.McpArgs.TryShapeSetAt<global::FxExec.TreeNode>(__el, \"children\", "
            + "__path + \".children\", __McpShape_FxExec_TreeNode, out var"),
            Compact(generated), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 declaring the array Required publishes it REQUIRED — the half a set binder could never "
                        + "express on its own")]
    public void A_declared_required_array_of_body_shapes_publishes_required()
    {
        var entry = Catalogue(Emit(Fixture(required: "Required = [\"nodes\"],")));

        Assert.Contains("new(\"nodes\", \"array\", true, null, false, null)", entry, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "AC1 a whole tree reaches the action, nested, in the order it was sent")]
    public void A_tree_reaches_the_action_in_order()
    {
        Assert.Equal(
            "a(1)[b(2),c(0)[d(3)]]",
            Seen(Ok("""
                {"nodes":[{"title":"a","size":1,"children":[
                    {"title":"b","size":2},
                    {"title":"c","children":[{"title":"d","size":3}]}]}]}
                """)));
    }

    [Fact(DisplayName = "AC1 an ABSENT member binds to null and the ACTION decides what that means — the binder "
                        + "invents no default of its own")]
    public void An_absent_member_binds_to_null_and_the_action_decides()
    {
        Assert.Equal("(untitled)(0)", Seen(Ok("""{"nodes":[{}]}""")));
    }

    [Fact(DisplayName = "AC1 a member sent with the WRONG JSON type binds to the same null an absent one does, "
                        + "exactly as an optional scalar argument already does")]
    public void A_wrongly_typed_member_binds_to_the_same_null_an_absent_one_does()
    {
        Assert.Equal(Seen(Ok("""{"nodes":[{}]}""")), Seen(Ok("""{"nodes":[{"title":7,"size":"big"}]}""")));
    }

    [Fact(DisplayName = "AC1 an ABSENT array is not the same answer as an EMPTY one, and an absent children list "
                        + "is not the same as an empty one either")]
    public void An_absent_array_and_an_empty_array_are_different_answers()
    {
        Assert.Equal("(absent)", Seen(Ok("{}")));
        Assert.Equal("(absent)", Seen(Ok("""{"nodes":null}""")));
        Assert.Equal("(none)", Seen(Ok("""{"nodes":[]}""")));
        Assert.Equal("a(0)", Seen(Ok("""{"nodes":[{"title":"a"}]}""")));
        Assert.Equal("a(0)[]", Seen(Ok("""{"nodes":[{"title":"a","children":[]}]}""")));
    }

    [Fact(DisplayName = "AC1 an element that is not an OBJECT is refused naming its index, never skipped — a "
                        + "skipped element is indistinguishable from one that was never sent")]
    public void An_element_that_is_not_an_object_is_refused_naming_its_index()
    {
        var refusal = Error("""{"nodes":[{"title":"a"},7,{"title":"c"}]}""");

        Assert.Contains("nodes[1]", refusal, StringComparison.Ordinal);
        Assert.Contains("must be an object", refusal, StringComparison.Ordinal);
        Assert.Contains("nothing was written", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("Thing not found or access denied", refusal, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 a bad element DEEP in the tree is refused by the path that reaches it, not by the "
                        + "top-level argument name")]
    public void A_bad_element_deep_in_the_tree_is_refused_by_its_path()
    {
        var refusal = Error("""{"nodes":[{"title":"a","children":[{"title":"b"},"oops"]}]}""");

        Assert.Contains("nodes[0].children[1]", refusal, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 a children value that is not an ARRAY is refused by its path rather than read as no "
                        + "children at all")]
    public void A_children_value_that_is_not_an_array_is_refused()
    {
        var refusal = Error("""{"nodes":[{"title":"a","children":"b"}]}""");

        Assert.Contains("nodes[0].children", refusal, StringComparison.Ordinal);
        Assert.Contains("must be an array of objects", refusal, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 a member the element's own shape declares NON-NULLABLE is required, and its absence "
                        + "is refused by path rather than defaulted")]
    public void A_non_nullable_member_is_required_and_refused_by_path()
    {
        var refusal = Error("""{"strict":[{"title":"a"},{}]}""");

        Assert.Contains("strict[1]", refusal, StringComparison.Ordinal);
        Assert.Contains("'title'", refusal, StringComparison.Ordinal);
        Assert.Contains("must be present and a string", refusal, StringComparison.Ordinal);
    }


    [Fact(DisplayName = "AC1 an element with NO positional constructor is refused BY NAME — there is no declared "
                        + "member list to walk, and guessing one is deserializing")]
    public void An_element_with_no_positional_constructor_is_refused_by_name()
    {
        var reported = Only(Diagnostics(Fixture(nodes: "IReadOnlyList<Opaque>? nodes")), "APILITE007");

        Assert.Contains("nodes", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("FxExec.Opaque", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("DESERIALIZING", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 an element MEMBER with no binder is refused BY NAME, naming the member and the shape "
                        + "it sits on")]
    public void An_element_member_with_no_binder_is_refused_by_name()
    {
        var reported = Only(Diagnostics(Fixture(nodes: "IReadOnlyList<Unreadable>? nodes")), "APILITE007");

        Assert.Contains("nodes", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("FxExec.Unreadable", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Link", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 an element MEMBER bound through a GUARD binder is refused BY NAME: that binder words "
                        + "its refusal around an argument NAME, and inside an element there is only a path")]
    public void An_element_member_bound_through_a_guard_binder_is_refused_by_name()
    {
        var reported = Only(Diagnostics(Fixture(nodes: "IReadOnlyList<Dated>? nodes")), "APILITE007");

        Assert.Contains("FxExec.Dated", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("TryDate", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("PATH", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 a set whose element is a SCALAR with no set reading is still refused by the same "
                        + "named diagnostic — the vocabulary is stated, not widened")]
    public void A_set_of_a_scalar_with_no_set_reading_is_still_refused()
    {
        var reported = Only(Diagnostics(Fixture(nodes: "IReadOnlyList<int>? counts")), "APILITE007");

        Assert.Contains("counts", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("string or Guid", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("DESERIALIZING", reported.GetMessage(), StringComparison.Ordinal);
    }


    private static string Seen(string text)
    {
        const string marker = "nodes=";
        var start = text.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"the action reported no nodes at all: {text}");
        return text[(start + marker.Length)..];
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

        var invoked = run.Invoke(host, ["thing.import", null, pat, "1", Caller, doc.RootElement]);
        Assert.True(invoked is Task<string>,
            "the generated dispatcher did not route 'thing.import' to a wrapper at all");
        return ((Task<string>)invoked!).GetAwaiter().GetResult();
    }

    private static readonly Lazy<Type> Compiled = new(BuildRunnable, isThreadSafe: true);

    private static Type BuildRunnable()
    {
        var (withWrappers, produced, _) = GeneratorCompileHarness.Run(Compile(Fixture()), new McpToolGenerator());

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

        return Assembly.Load(image.ToArray()).GetType("FxExec.FixtureHost")!;
    }

    private static readonly MetadataReference[] Shipped = GeneratorCompileHarness.ShippedReferences();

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

    private static int Occurrences(string text, string needle)
    {
        var count = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
            count++;
        return count;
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
        GeneratorCompileHarness.Compile("Fx", source, Shipped);

    private static string Fixture(string nodes = "IReadOnlyList<TreeNode>? nodes", string required = "") =>
        FixtureTemplate
            .Replace("{NODES}", nodes, StringComparison.Ordinal)
            .Replace("{REQUIRED}", required, StringComparison.Ordinal);

    private const string FixtureTemplate = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace FxExec
        {
            public sealed record TreeNode(string? Title, int? Size, IReadOnlyList<TreeNode>? Children);

            public sealed record Strict(string Title);

            public sealed record Unreadable(Uri Link);

            public sealed record Dated(string? Title, DateTime? At);

            public sealed class Opaque
            {
                public string? Title { get; set; }
            }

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
                [McpTool("thing.import",
                    Description = "import a tree of things",
                    {REQUIRED}
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Import({NODES}, IReadOnlyList<Strict>? strict) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "nodes=" + Describe(nodes) }));

                private static string Describe(object? nodes) => nodes switch
                {
                    null => "(absent)",
                    IReadOnlyList<TreeNode> { Count: 0 } => "(none)",
                    IReadOnlyList<TreeNode> tree => string.Join(",", tree.Select(One)),
                    IReadOnlyList<Strict> { Count: 0 } => "(none)",
                    IReadOnlyList<Strict> tight => string.Join(",", tight.Select(x => x.Title)),
                    _ => "(unknown)",
                };

                private static string One(TreeNode n) =>
                    (n.Title ?? "(untitled)") + "(" + (n.Size ?? 0) + ")"
                    + (n.Children is null ? "" : "[" + string.Join(",", n.Children.Select(One)) + "]");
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
}
