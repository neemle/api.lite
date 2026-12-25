using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedCollectionMcpTests
{
    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxCollectionReport
        {
            public sealed record Item([property: Required] string? Name = null);
            public sealed record Basket([property: Valid] __MEMBER__ Items);
            public sealed class Thing { public string Seen { get; set; } = ""; }
            public static class ThingView { public static string Render(Thing thing) => thing.Seen; }
            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))] public sealed class ThingJson { }
            public sealed class ReportController
            {
                [McpTool("report.one", Description = "d", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> One(Basket body) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "ran" }));
            }
            [McpToolHost]
            public partial class FixtureHost
            {
                public FixtureHost() { }
                private sealed record Arg(
                    string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [new Arg("id", "string", true)]),
                };
            }
        }
        """;

    private static (Diagnostic[] Found, string Text) Generate(string member)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "CollectionMcpReport", Fixture.Replace("__MEMBER__", member, Ordinal),
            GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        var text = string.Concat(run.Output.SyntaxTrees.Select(tree => tree.ToString()));
        return ([.. run.Diagnostics], text);
    }

    [Theory(DisplayName = "[UC-025] a list of shapes an MCP tool binds is validated, element by element")]
    [InlineData("IReadOnlyList<Item>")]
    [InlineData("List<Item>")]
    public void A_list_of_shapes_is_bound_and_checked(string member)
    {
        var (found, text) = Generate(member);

        Assert.DoesNotContain(found, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(found, d => d.Id is "APILITE030" or "APILITE033");
        Assert.Contains("GeneratedValidation.Validate(", text, Ordinal);
        Assert.Contains("__validAt", text, Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-025] a collection type the MCP binder does not bind is a build error, never a "
                          + "silent skip")]
    [InlineData("Item[]")]
    [InlineData("IReadOnlyCollection<Item>")]
    public void A_collection_the_binder_does_not_bind_is_a_build_error(string member)
    {
        var (found, text) = Generate(member);

        var refused = Assert.Single(found, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("APILITE007", refused.Id);
        Assert.Contains("that type has no binder", refused.GetMessage(), Ordinal);
        Assert.DoesNotContain("GeneratedValidation.Validate(", text, Ordinal);
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 AC12] a list of nullable shapes an MCP tool binds builds with no error "
                          + "and no nullable warning, and reads a null element")]
    [InlineData("IReadOnlyList<Item?>")]
    [InlineData("List<Item?>")]
    public void A_list_of_nullable_shapes_builds_clean(string member)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "CollectionMcpNullable", Fixture.Replace("__MEMBER__", member + "?", Ordinal),
            GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        var text = string.Concat(run.Output.SyntaxTrees.Select(tree => tree.ToString()));

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var blocking = run.Output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error || d.Id.StartsWith("CS86", Ordinal));
        var shown = string.Join(" | ", blocking.Select(d => d.Id + " " + d.Location.GetLineSpan().StartLinePosition
            + " " + d.GetMessage()));
        Assert.True(shown.Length == 0, shown);
        Assert.Contains("TryNullableShapeSet<global::FxCollectionReport.Item?>", text, Ordinal);
        Assert.DoesNotContain("TryShapeSet<", text, Ordinal);
        Assert.DoesNotContain("Item?(", text, Ordinal);
    }

    private static string Blocking(string source)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "CollectionMcpWarnings", source, GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        return string.Join(" | ", run.Output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error
                || (d.Severity == DiagnosticSeverity.Warning && d.Id.StartsWith("CS8", Ordinal)))
            .Select(d => d.Id + " " + d.GetMessage()));
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 R1] a body member that is a non-nullable list of any bound element shape "
                          + "builds with no nullable warning, as a warnings-as-errors consumer needs")]
    [InlineData("List<Item?>")]
    [InlineData("IReadOnlyList<Item?>")]
    [InlineData("List<Item>")]
    [InlineData("IReadOnlyList<Item>")]
    [InlineData("List<Item?>?")]
    public void A_non_nullable_list_member_builds_without_a_warning(string member)
    {
        Assert.Equal("", Blocking(Fixture.Replace("__MEMBER__", member, Ordinal)));
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 R1] a list of strings or Guids, as a body member and as a parameter, "
                          + "builds with no nullable warning")]
    [InlineData("public sealed record Basket(List<string> Tags, IReadOnlyList<Guid> Ids, List<Item> Items);")]
    [InlineData("public sealed record Basket([property: Valid] List<Item> Items, IReadOnlyList<string>? Tags = null);")]
    public void A_list_of_scalars_builds_without_a_warning(string basket)
    {
        var source = Fixture
            .Replace("public sealed record Basket([property: Valid] __MEMBER__ Items);", basket, Ordinal)
            .Replace("One(Basket body)", "One(Basket body, IReadOnlyList<string> ids, List<Guid> uids)", Ordinal);

        Assert.Equal("", Blocking(source));
    }

    [Fact(DisplayName = "[UC-025] [APIL-110 R3] the public readers of a list of shapes take five parameters at most")]
    public void The_nullable_readers_take_five_parameters()
    {
        var methods = typeof(McpArgs).GetMethods()
            .Where(m => m.Name is "TryNullableShapeSet" or "TryNullableShapeSetAt").ToArray();

        Assert.Equal(2, methods.Length);
        Assert.All(methods, method => Assert.InRange(method.GetParameters().Length, 1, 5));
    }

    private static readonly string[] Elements =
        ["string", "string?", "Guid", "Item", "Item?", "Point", "int", "Guid?", "Color", "List<string>"];

    private static readonly string[] Bound = ["string", "string?", "Guid", "Guid?", "Item", "Item?", "Point"];

    private static readonly string[] Containers = ["List<{0}>", "IReadOnlyList<{0}>", "{0}[]"];

    public static TheoryData<string, string, bool, bool> Matrix()
    {
        var data = new TheoryData<string, string, bool, bool>();
        foreach (var element in Elements)
            foreach (var container in Containers)
                foreach (var nullable in new[] { false, true })
                    foreach (var body in new[] { true, false })
                        data.Add(element, container, nullable, body);
        return data;
    }

    private static string Classified(string element, string container, bool nullable, bool body)
    {
        var type = string.Format(System.Globalization.CultureInfo.InvariantCulture, container, element)
            + (nullable ? "?" : "");
        var declared = "public readonly record struct Point(string? Name = null); public enum Color { Red } "
            + (body
                ? "public sealed record Basket(" + type + " Items" + (nullable ? " = null" : "") + ");"
                : "public sealed record Basket(string? Unused = null);");
        var source = (Fixture + " namespace System.Shop { public sealed record Line(string? Name = null); } "
            + "namespace FxCollectionReport { public sealed class Names : List<string> { } }")
            .Replace("public sealed record Basket([property: Valid] __MEMBER__ Items);", declared, Ordinal)
            .Replace("One(Basket body)", body ? "One(Basket body)" : "One(" + type + " items"
                + (nullable ? " = null" : "") + ")", Ordinal);
        var compilation = GeneratorCompileHarness.Compile(
            "CollectionMcpMatrix", source, GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        var broken = run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error
            || (d.Severity == DiagnosticSeverity.Warning && d.Id.StartsWith("CS8", Ordinal))).ToArray();
        if (broken.Length > 0) return "broken: " + string.Join(" | ", broken.Select(d => d.Id + " " + d.GetMessage()));
        return run.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error && d.Id.StartsWith("APILITE", Ordinal))
            ? "refused" : "clean";
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 R1] every list shape either builds with no error and no nullable warning "
                          + "or is refused by a generator diagnostic, as a body member and as a tool parameter")]
    [MemberData(nameof(Matrix))]
    public void A_list_shape_builds_clean_or_is_refused_by_a_diagnostic(
        string element, string container, bool nullable, bool body)
    {
        var supported = !container.StartsWith("{0}", Ordinal) && Bound.Contains(element);

        Assert.Equal(supported ? "clean" : "refused", Classified(element, container, nullable, body));
    }

    private static readonly string[] Delivering =
    [
        "Tuple<string, string>", "Tuple<string, int>", "Version", "System.Net.Cookie",
        "System.Net.Http.Headers.NameValueHeaderValue", "System.Shop.Line", "Guid?",
    ];

    private static readonly string[] Undelivering =
        ["List<string>", "Names", "int", "Color", "int?", "bool?", "double?"];

    private static readonly string[] Undecided =
    [
        "KeyValuePair<string, string>", "TimeSpan", "ValueTuple<string, string>", "Uri", "DateTimeOffset", "DateTime",
        "long", "object",
    ];

    public static TheoryData<string, string, bool, bool> Probed()
    {
        var data = new TheoryData<string, string, bool, bool>();
        foreach (var element in Delivering.Concat(Undelivering).Concat(Undecided))
            foreach (var container in Containers.Take(2))
                foreach (var body in new[] { true, false })
                    data.Add(element, container, true, body);
        return data;
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 B1] an element that delivered data on main still builds, one that "
                          + "delivers nothing is refused by a diagnostic, and none of the others builds broken")]
    [MemberData(nameof(Probed))]
    public void An_element_is_judged_by_what_it_delivers(string element, string container, bool nullable, bool body)
    {
        var outcome = Classified(element, container, nullable, body);

        if (Delivering.Contains(element)) Assert.Equal("clean", outcome);
        else if (Undelivering.Contains(element)) Assert.Equal("refused", outcome);
        else Assert.DoesNotContain("broken", outcome, Ordinal);
    }

    private const string Delivery = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace System.Shop { public sealed record Line(string? Name = null); }

        namespace FxDeliver
        {
            public sealed record Bag(__LIST__? Items = null);
            public sealed class Thing { public string Seen { get; set; } = ""; }
            public static class ThingView { public static string Render(Thing thing) => thing.Seen; }
            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))] public sealed class ThingJson { }
            public sealed class ReportController
            {
                private static Task<Outcome<Thing>> Seen(__LIST__? items) => Task.FromResult(Outcome<Thing>.Ok(
                    new Thing { Seen = string.Join(";", (items ?? []).Select(x => x?.ToString())) }));

                [McpTool("report.one", Description = "d", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> One(Bag body) => Seen(body.Items);

                [McpTool("report.two", Description = "d", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Two(__LIST__? items = null) => Seen(items);
            }
            [McpToolHost]
            public partial class FixtureHost
            {
                public FixtureHost() { }
                public Task<string>? Run(string name, IServiceProvider scope, McpCaller pat, string id, Guid userId,
                    System.Text.Json.JsonElement arguments) => GeneratedTool(name, scope, pat, id, userId, arguments);
                private sealed record Arg(
                    string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [new Arg("id", "string", true)]),
                };
            }
        }
        """;

    private static string Delivered(string list, string tool, string arguments)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "CollectionMcpDelivery", Delivery.Replace("__LIST__", list, Ordinal),
            GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        var host = GeneratorCompileHarness.EmitAndLoad(run).GetType("FxDeliver.FixtureHost")!;
        using var parsed = JsonDocument.Parse(arguments);
        var caller = Guid.NewGuid();
        var started = host.GetMethod("Run")!.Invoke(Activator.CreateInstance(host), [
            tool, null, new McpCaller(caller.ToString()), "1", caller, parsed.RootElement]);
        using var answer = JsonDocument.Parse(((Task<string>)started!).GetAwaiter().GetResult());
        return answer.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 B1] the shapes that delivered data on main deliver the same data, as a "
                          + "body member and as a tool parameter")]
    [InlineData("List<Tuple<string, string>>", """{"items":[{"item1":"a","item2":"b"}]}""", "(a, b)")]
    [InlineData("IReadOnlyList<Tuple<string, int>>", """{"items":[{"item1":"a","item2":7}]}""", "(a, 7)")]
    [InlineData("List<Version>", """{"items":[{"major":1,"minor":2,"build":3,"revision":4}]}""", "1.2.3.4")]
    [InlineData("List<System.Net.Cookie>", """{"items":[{"name":"a","value":"b","path":"/","domain":"x"}]}""", "a=b")]
    [InlineData("List<System.Shop.Line>", """{"items":[{"name":"a"}]}""", "Line { Name = a }")]
    [InlineData("List<Guid?>", """{"items":[{"value":"6d0c6c64-61d2-4f6c-a8a0-0d2a0a7e1f11"}]}""",
        "6d0c6c64-61d2-4f6c-a8a0-0d2a0a7e1f11")]
    public void A_shape_that_delivered_on_main_still_delivers(string list, string arguments, string expected)
    {
        Assert.Equal(expected, Delivered(list, "report.one", arguments));
        Assert.Equal(expected, Delivered(list, "report.two", arguments));
    }

    [Theory(DisplayName = "[SEC][UC-025] [APIL-110] a hand caller of the nullable reader gets an exception for a "
                          + "path that does not end in a member name, never a silent null")]
    [InlineData("body.items[0]")]
    [InlineData("items[0]")]
    [InlineData("outer.")]
    [InlineData("")]
    public void The_nullable_reader_refuses_a_path_without_a_member_name(string path)
    {
        Assert.Throws<ArgumentException>(() =>
            McpArgs.TryNullableShapeSetAt<string>(Of("""{"a":[null]}"""), path, Name, out _, out _));
    }

    [Fact(DisplayName = "[UC-025] [APIL-110] the nullable reader reads the member a path ends in")]
    public void The_nullable_reader_reads_the_last_segment_of_the_path()
    {
        var read = McpArgs.TryNullableShapeSetAt<string?>(
            Of("""{"a":[null,{"n":"x"}]}"""), "body.a", Name, out var value, out _);

        Assert.True(read);
        Assert.Equal(new string?[] { null, "x" }, value);
    }

    private static string Normalized(string member)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "CollectionMcpSchema", Fixture.Replace("__MEMBER__", member + "?", Ordinal),
            GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        return string.Concat(run.Output.SyntaxTrees.Where(tree => !tree.FilePath.Contains("Validators", Ordinal))
                .Select(tree => tree.ToString()))
            .Replace("TryNullableShapeSet", "TryShapeSet", Ordinal).Replace("Item?", "Item", Ordinal);
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 AC12] the published tool schema and the rest of the wrapper of a list of "
                          + "nullable shapes are those of the list of shapes")]
    [InlineData("List<Item>", "List<Item?>")]
    [InlineData("IReadOnlyList<Item>", "IReadOnlyList<Item?>")]
    public void The_schema_of_a_nullable_list_is_unchanged(string plain, string nullable)
    {
        Assert.Equal(Normalized(plain), Normalized(nullable));
    }

    [Fact(DisplayName = "[UC-025] [APIL-110 AC12] a list of nullable shapes nested in the element of a list builds "
                        + "clean and reads a null at both levels")]
    public void A_nested_list_of_nullable_shapes_builds_clean()
    {
        var source = Fixture.Replace(
            "public sealed record Basket([property: Valid] __MEMBER__ Items);",
            "public sealed record Group([property: Valid] List<Item?>? Members = null); "
            + "public sealed record Basket([property: Valid] List<Group?>? Items = null);", Ordinal);
        var compilation = GeneratorCompileHarness.Compile(
            "CollectionMcpNested", source, GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        var text = string.Concat(run.Output.SyntaxTrees.Select(tree => tree.ToString()));

        var blocking = run.Output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error || d.Id.StartsWith("CS86", Ordinal));
        Assert.True(!blocking.Any(), string.Join(" | ", blocking.Select(d => d.Id + " " + d.GetMessage())));
        Assert.Contains("TryNullableShapeSet<global::FxCollectionReport.Group?>", text, Ordinal);
        Assert.Contains("TryNullableShapeSetAt<global::FxCollectionReport.Item?>", text, Ordinal);
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 AC12] a list of shapes that are not nullable keeps the reading that "
                          + "refuses a null element")]
    [InlineData("IReadOnlyList<Item>")]
    [InlineData("List<Item>")]
    public void A_list_of_non_nullable_shapes_keeps_the_strict_reading(string member)
    {
        var (_, text) = Generate(member);

        Assert.Contains("TryShapeSet<global::FxCollectionReport.Item>", text, Ordinal);
        Assert.DoesNotContain("TryNullableShapeSet", text, Ordinal);
    }

    private static System.Text.Json.JsonElement Of(string json) =>
        System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();

    private static bool Name(System.Text.Json.JsonElement element, string at, out string? value, out string error)
    {
        value = element.GetProperty("n").GetString();
        error = "";
        return true;
    }

    [Fact(DisplayName = "[UC-025] [APIL-110 AC12] TryNullableShapeSet keeps a null element as null, in its place")]
    public void The_nullable_reader_keeps_a_null_element()
    {
        var read = McpArgs.TryNullableShapeSet<string?>(
            Of("""{"a":[null,{"n":"x"},null]}"""), "a", Name, out var value, out var error);

        Assert.True(read);
        Assert.Equal("", error);
        Assert.Equal(new string?[] { null, "x", null }, value);
    }

    [Theory(DisplayName = "[SEC][UC-025] [APIL-110 AC12] the nullable reader still refuses a non-object element, with "
                          + "the path of the element")]
    [InlineData("""{"a":[{"n":"x"},1]}""", "outer.a[1] is a number")]
    [InlineData("""{"a":[null,"s"]}""", "outer.a[1] is a string")]
    [InlineData("""{"a":[[]]}""", "outer.a[0] is a array")]
    public void The_nullable_reader_refuses_a_foreign_element(string json, string message)
    {
        var read = McpArgs.TryNullableShapeSetAt<string>(Of(json), "outer.a", Name, out var value, out var error);

        Assert.False(read);
        Assert.Null(value);
        Assert.Contains(message, error, Ordinal);
        Assert.Contains("must be an object", error, Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] [APIL-110 AC12] the strict reader refuses a null element as it always did")]
    public void The_strict_reader_refuses_a_null_element()
    {
        var json = Of("""{"a":[{"n":"x"},null]}""");

        var read = McpArgs.TryShapeSet<string>(json, "a", Name, out var value, out var error);

        Assert.False(read);
        Assert.Null(value);
        Assert.Contains("a[1] is a null", error, Ordinal);
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 AC12] an absent or null list is no list, for both readers")]
    [InlineData("{}")]
    [InlineData("""{"a":null}""")]
    public void An_absent_list_is_not_an_error(string json)
    {
        Assert.True(McpArgs.TryNullableShapeSet<string>(Of(json), "a", Name, out var nullable, out _));
        Assert.True(McpArgs.TryShapeSet<string>(Of(json), "a", Name, out var strict, out _));
        Assert.Null(nullable);
        Assert.Null(strict);
    }
}
