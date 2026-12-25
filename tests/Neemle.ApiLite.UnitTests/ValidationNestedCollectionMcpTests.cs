using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.ValidationNestedCollectionFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedCollectionMcpTests
{
    private static readonly string Fixture = McpSource("FxCollectionReport", string.Join("\n",
        "public sealed record Item([property: Required] string? Name = null);",
        "public sealed record Basket([property: Valid] __MEMBER__ Items);",
        "public sealed class ReportController",
        "{",
        McpTool("report.one"),
        "    public Task<Outcome<Thing>> One(Basket body) =>",
        "        Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = \"ran\" }));",
        "}"));

    private static (Diagnostic[] Found, string Text) Generate(string member)
    {
        var run = McpRun(Fixture.Replace("__MEMBER__", member, Ordinal));
        return ([.. run.Diagnostics], string.Concat(run.Output.SyntaxTrees.Select(tree => tree.ToString())));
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
        var run = McpRun(Fixture.Replace("__MEMBER__", member + "?", Ordinal));
        var text = string.Concat(run.Output.SyntaxTrees.Select(tree => tree.ToString()));

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("", Broken(run));
        Assert.Contains("TryNullableShapeSet<global::FxCollectionReport.Item?>", text, Ordinal);
        Assert.DoesNotContain("TryShapeSet<", text, Ordinal);
        Assert.DoesNotContain("Item?(", text, Ordinal);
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
        Assert.Equal("", Broken(McpRun(Fixture.Replace("__MEMBER__", member, Ordinal))));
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

        Assert.Equal("", Broken(McpRun(source)));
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

    private static readonly string[] Delivering =
    [
        "Tuple<string, string>", "Tuple<string, int>", "Version", "System.Net.Cookie",
        "System.Net.Http.Headers.NameValueHeaderValue", "System.Shop.Line", "Guid?", "FxHost.Doc", "FxHost.Sku",
        "FxHost.Code", "FxHost.Labelled", "FxHost.Money", "FxHost.Span2", "FxHost.Outer",
    ];

    private static readonly string[] Undelivering =
    [
        "List<string>", "SortedSet<string>", "System.Collections.Concurrent.ConcurrentBag<string>", "Names", "int",
        "Color", "int?", "bool?", "double?",
    ];

    private static readonly string[] Undecided =
    [
        "KeyValuePair<string, string>", "TimeSpan", "ValueTuple<string, string>", "Uri", "DateTimeOffset", "DateTime",
        "long", "object",
    ];

    private static readonly string[] HostAssemblies =
        ["SystemsAdmin.Api", "System.Shop.Api", "Systematic", "SystemX.Contracts"];

    private static TheoryData<string, string, bool, bool> Rows(
        IEnumerable<string> elements, IEnumerable<string> containers, bool[] nullables)
    {
        var data = new TheoryData<string, string, bool, bool>();
        foreach (var element in elements)
            foreach (var container in containers)
                foreach (var nullable in nullables)
                    foreach (var body in new[] { true, false }) data.Add(element, container, nullable, body);
        return data;
    }

    public static TheoryData<string, string, bool, bool> Matrix() => Rows(Elements, Containers, [false, true]);

    public static TheoryData<string, string, bool, bool> Probed() =>
        Rows(Delivering.Concat(Undelivering).Concat(Undecided), Containers.Take(2), [true]);

    public static TheoryData<string, bool> Hosts()
    {
        var data = new TheoryData<string, bool>();
        foreach (var name in HostAssemblies)
            foreach (var library in new[] { false, true }) data.Add(name, library);
        return data;
    }

    private static string Source(string element, string container, bool nullable, bool body, string host)
    {
        var type = string.Format(System.Globalization.CultureInfo.InvariantCulture, container, element)
            + (nullable ? "?" : "");
        var declared = "public readonly record struct Point(string? Name = null); public enum Color { Red } "
            + (body
                ? "public sealed record Basket(" + type + " Items" + (nullable ? " = null" : "") + ");"
                : "public sealed record Basket(string? Unused = null);");
        return (Fixture + ShopLine + "namespace FxCollectionReport { public sealed class Names : List<string> { } } "
            + host)
            .Replace("public sealed record Basket([property: Valid] __MEMBER__ Items);", declared, Ordinal)
            .Replace("One(Basket body)", body ? "One(Basket body)" : "One(" + type + " items"
                + (nullable ? " = null" : "") + ")", Ordinal);
    }

    private static string Judged(GeneratorCompileHarness.Outcome run)
    {
        var broken = Broken(run);
        if (broken.Length > 0) return "broken: " + broken;
        return run.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error && d.Id.StartsWith("APILITE", Ordinal))
            ? "refused" : "clean";
    }

    private static string Classified(string element, string container, bool nullable, bool body) =>
        Judged(McpRun(Source(element, container, nullable, body, HostCollections), "CollectionMcpMatrix"));

    private static string Hosted(string assembly, bool library, string element, bool body)
    {
        if (!library) return Judged(McpRun(Source(element, "List<{0}>", true, body, HostCollections), assembly, false));
        var host = GeneratorCompileHarness.Compile(
            assembly, HostCollections, GeneratorCompileHarness.ShippedReferences(), uniqueName: false);
        using var image = new MemoryStream();
        Assert.True(host.Emit(image).Success);
        return Judged(McpRun(Source(element, "List<{0}>", true, body, ""), "CollectionMcpMain", true,
            MetadataReference.CreateFromImage(image.ToArray())));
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

    [Theory(DisplayName = "[UC-025] [APIL-110 R6] a host collection type is bound whatever its assembly is called, in "
                          + "its own assembly or in a library, while a framework collection stays refused")]
    [MemberData(nameof(Hosts))]
    public void A_host_collection_in_an_assembly_named_like_the_framework_is_bound(string assembly, bool library)
    {
        foreach (var element in new[] { "FxHost.Doc", "FxHost.Sku", "FxHost.Labelled", "FxHost.Money" })
            foreach (var body in new[] { true, false })
                Assert.Equal("clean", Hosted(assembly, library, element, body));
        Assert.Equal("refused", Hosted(assembly, false, "List<string>", true));
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 R6] against the reference assemblies of the framework, where List<T> is "
                          + "defined in System.Collections, a framework collection is refused and a host one is bound")]
    [InlineData("List<string>", "refused")]
    [InlineData("FxHost.Doc", "clean")]
    [InlineData("FxHost.Money", "clean")]
    public void A_framework_collection_of_the_reference_assemblies_is_refused(string element, string verdict)
    {
        var source = Source(element, "List<{0}>", true, true, HostCollections);

        Assert.Equal(verdict, Judged(McpRunOn(source, "CollectionMcpPack", true, PackReferences())));
    }

    private static string Delivered(string list, string tool, string arguments) =>
        McpText(McpCall(Delivery(list), "FxDeliver", tool, arguments));

    [Theory(DisplayName = "[UC-025] [APIL-110 B1] the shapes that delivered data on main deliver the same data, as a "
                          + "body member and as a tool parameter")]
    [InlineData("List<Tuple<string, string>>", """{"items":[{"item1":"a","item2":"b"}]}""", "(a, b)")]
    [InlineData("IReadOnlyList<Tuple<string, int>>", """{"items":[{"item1":"a","item2":7}]}""", "(a, 7)")]
    [InlineData("List<Version>", """{"items":[{"major":1,"minor":2,"build":3,"revision":4}]}""", "1.2.3.4")]
    [InlineData("List<System.Net.Cookie>", """{"items":[{"name":"a","value":"b","path":"/","domain":"x"}]}""", "a=b")]
    [InlineData("List<System.Shop.Line>", """{"items":[{"name":"a"}]}""", "Line { Name = a }")]
    [InlineData("List<Guid?>", """{"items":[{"value":"6d0c6c64-61d2-4f6c-a8a0-0d2a0a7e1f11"}]}""",
        "6d0c6c64-61d2-4f6c-a8a0-0d2a0a7e1f11")]
    [InlineData("List<FxHost.Doc>", """{"items":[{"name":"a"}]}""", "a")]
    [InlineData("IReadOnlyList<FxHost.Sku>", """{"items":[{"value":"a"}]}""", "a")]
    [InlineData("List<FxHost.Code>", """{"items":[{"value":"a"}]}""", "a")]
    [InlineData("List<FxHost.Labelled>", """{"items":[{"name":"a"}]}""", "a")]
    [InlineData("List<FxHost.Money>", """{"items":[{"amount":1.5}]}""", "1.5")]
    [InlineData("List<FxHost.Span2>", """{"items":[{"x":1,"y":2}]}""", "X = 1, Y = 2")]
    [InlineData("List<FxHost.Outer>", """{"items":[{"id":"o","docs":[{"name":"a"},{"name":"b"}]}]}""", "o:a,b")]
    public void A_shape_that_delivered_on_main_still_delivers(string list, string arguments, string expected)
    {
        Assert.Equal(expected, Delivered(list, "report.one", arguments));
        Assert.Equal(expected, Delivered(list, "report.two", arguments));
    }

    private static string Normalized(string member) =>
        string.Concat(McpRun(Fixture.Replace("__MEMBER__", member + "?", Ordinal)).Output.SyntaxTrees
            .Where(tree => !tree.FilePath.Contains("Validators", Ordinal)).Select(tree => tree.ToString()))
            .Replace("TryNullableShapeSet", "TryShapeSet", Ordinal).Replace("Item?", "Item", Ordinal);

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
        var run = McpRun(Fixture.Replace(
            "public sealed record Basket([property: Valid] __MEMBER__ Items);",
            "public sealed record Group([property: Valid] List<Item?>? Members = null); "
            + "public sealed record Basket([property: Valid] List<Group?>? Items = null);", Ordinal));
        var text = string.Concat(run.Output.SyntaxTrees.Select(tree => tree.ToString()));

        Assert.Equal("", Broken(run));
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

    [Theory(DisplayName = "[SEC][UC-025] [APIL-110] a hand caller of the nullable reader gets an exception for a "
                          + "path that does not end in a member name, never a silent null")]
    [InlineData("body.items[0]")]
    [InlineData("items[0]")]
    [InlineData("outer.")]
    [InlineData("")]
    public void The_nullable_reader_refuses_a_path_without_a_member_name(string path)
    {
        Assert.Throws<ArgumentException>(() =>
            McpArgs.TryNullableShapeSetAt<string>(Element("""{"a":[null]}"""), path, Name, out _, out _));
    }

    [Fact(DisplayName = "[UC-025] [APIL-110] the nullable reader reads the member a path ends in")]
    public void The_nullable_reader_reads_the_last_segment_of_the_path()
    {
        var read = McpArgs.TryNullableShapeSetAt<string?>(
            Element("""{"a":[null,{"n":"x"}]}"""), "body.a", Name, out var value, out _);

        Assert.True(read);
        Assert.Equal(new string?[] { null, "x" }, value);
    }

    private static bool Name(JsonElement element, string at, out string? value, out string error)
    {
        value = element.GetProperty("n").GetString();
        error = "";
        return true;
    }

    [Fact(DisplayName = "[UC-025] [APIL-110 AC12] TryNullableShapeSet keeps a null element as null, in its place")]
    public void The_nullable_reader_keeps_a_null_element()
    {
        var read = McpArgs.TryNullableShapeSet<string?>(
            Element("""{"a":[null,{"n":"x"},null]}"""), "a", Name, out var value, out var error);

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
        var read = McpArgs.TryNullableShapeSetAt<string>(Element(json), "outer.a", Name, out var value, out var error);

        Assert.False(read);
        Assert.Null(value);
        Assert.Contains(message, error, Ordinal);
        Assert.Contains("must be an object", error, Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] [APIL-110 AC12] the strict reader refuses a null element as it always did")]
    public void The_strict_reader_refuses_a_null_element()
    {
        var json = Element("""{"a":[{"n":"x"},null]}""");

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
        Assert.True(McpArgs.TryNullableShapeSet<string>(Element(json), "a", Name, out var nullable, out _));
        Assert.True(McpArgs.TryShapeSet<string>(Element(json), "a", Name, out var strict, out _));
        Assert.Null(nullable);
        Assert.Null(strict);
    }
}
