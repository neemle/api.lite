using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ValidationNestedFixture;

namespace Neemle.ApiLite.Tests;

internal static class ValidationNestedCollectionFixture
{
    internal static readonly string[] Containers = ["ArrayOf", "ListOf", "ReadOnlyListOf", "CollectionOf"];

    internal const string Types = """
        public sealed class Line
        {
            [Required(ErrorMessage = "{Field} is needed")] public string? Name { get; set; }
            [MaxLength(3, ErrorMessage = "{Field} is too long")] public string? Code { get; set; }
        }
        public sealed class Plain { [Required] public string? Name { get; set; } }
        public sealed class ArrayOf { [Valid] public Line[]? Lines { get; set; } }
        public sealed class ListOf { [Valid] public List<Line>? Lines { get; set; } }
        public sealed class ReadOnlyListOf { [Valid] public IReadOnlyList<Line>? Lines { get; set; } }
        public sealed class CollectionOf { [Valid] public IReadOnlyCollection<Line>? Lines { get; set; } }
        public sealed class Sized { [MinItems(2), Valid] public List<Line>? Lines { get; set; } }
        public sealed class SizedAfter { [Valid, MinItems(2)] public List<Line>? Lines { get; set; } }
        public sealed class SizedMaybe { [Valid, MinItems(2)] public Optional<List<Line>> Lines { get; set; } }
        public sealed class Capped { [Valid, MaxItems(1)] public IReadOnlyList<Line>? Lines { get; set; } }
        public sealed class Maybe { [Valid] public Optional<List<Line>> Lines { get; set; } }
        public sealed class Holder { [Valid] public List<Line>? Lines { get; set; } }
        public sealed class Deep { [Valid] public Holder? Inner { get; set; } }
        public sealed class Plains { [Valid] public List<Plain>? Items { get; set; } }
        public sealed class Notes { [Valid] public IReadOnlyCollection<Plain>? Items { get; set; } }
        public sealed class Wrapped { [Valid] public Line? Only { get; set; } }
        public sealed class Reach { [Valid] public List<Wrapped>? Items { get; set; } }
        public class Basis { [Required] public string? Id { get; set; } }
        public sealed class Heir : Basis { [MaxLength(2)] public string? Code { get; set; } }
        public sealed class Kin { [Valid] public List<Basis>? Members { get; set; } }
        """;

    internal const string SayMethod =
        "public static string? Say(string? value) => value is null or \"ok\" ? null : \"unknown sku \" + value;";

    internal const string FineMethod =
        "public static int Calls; public static bool Fine(string? value) { Calls++; return value != \"bad\"; }";

    internal const string Shared = """
        public sealed class Line { [Required] public string? Name { get; set; } }
        public sealed class Bad { public string? N { get; set; } }
        public struct Pt { [Required] public string? P { get; set; } }
        public interface IRule { string? A { get; } }
        public sealed class Box<T> { [Required] public string? B { get; set; } }
        public abstract class Abs { [Required] public string? A { get; set; } }
        public sealed record Rec([property: Required] string R);
        public sealed class Shell { public sealed class Inner { [Required] public string? Id { get; set; } } }
        """;

    internal static Built Hosted(string member) =>
        Build(Shared + "public sealed class Host { [Valid] public " + member + " Member { get; set; } }");

    internal static object Line(Assembly assembly, string? name, string? code = "ok") =>
        New(assembly, "Line", ("Name", name), ("Code", code));

    internal static object Plain(Assembly assembly, string? name) => New(assembly, "Plain", ("Name", name));

    public static TheoryData<string> ContainerNames()
    {
        var data = new TheoryData<string>();
        foreach (var name in Containers) data.Add(name);
        return data;
    }

    internal sealed class Probe
    {
        private readonly Lazy<Built> built;

        private readonly Lazy<Assembly> loaded;

        internal Probe(string declarations)
        {
            built = new(() => Build(declarations));
            loaded = new(() => built.Value.Load());
        }

        internal Built Built => built.Value;

        internal Assembly A => loaded.Value;

        internal object Good => Line(A, "n");
    }

    internal static string Wire(string space, params string[] types) => "namespace " + space + " { "
        + string.Concat(types.Select(type => "[JsonSerializable(typeof(" + type + "))] "))
        + "[JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web)] "
        + "public partial class Wire : JsonSerializerContext { } }";

    internal static string Text(GeneratorCompileHarness.Outcome run) =>
        string.Concat(run.Output.SyntaxTrees.Select(tree => tree.ToString()));

    internal static object Optioned(Assembly assembly, object? list, bool present = true) =>
        Wrap(typeof(List<>).MakeGenericType(assembly.GetType("Probe.Line")!), list, present);

    internal static object Items(Assembly assembly, string container, string element, params object?[] items)
    {
        var type = assembly.GetType(element.Contains('.', StringComparison.Ordinal) ? element : "Probe." + element)!;
        if (container == "ArrayOf") return Array(type, items);
        var queue = container == "CollectionOf";
        var list = Activator.CreateInstance((queue ? typeof(Queue<>) : typeof(List<>)).MakeGenericType(type))!;
        var add = list.GetType().GetMethod(queue ? "Enqueue" : "Add")!;
        foreach (var item in items) add.Invoke(list, [item]);
        return list;
    }

    internal static object Holding(Assembly assembly, string container, params object?[] lines) =>
        New(assembly, container, ("Lines", Items(assembly, container, "Line", lines)));

    private static Array Array(Type element, object?[] items)
    {
        var array = System.Array.CreateInstance(element, items.Length);
        for (var i = 0; i < items.Length; i++) array.SetValue(items[i], i);
        return array;
    }

    private const string McpHeader = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        """;

    private const string McpCommon = """
        public sealed class Thing { public string Seen { get; set; } = ""; }
        public static class ThingView { public static string Render(Thing thing) => thing.Seen; }
        [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))] public sealed class ThingJson { }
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
        """;

    private const string McpRunner = """
        public partial class FixtureHost
        {
            public Task<string>? Run(string name, IServiceProvider scope, McpCaller pat, string id, Guid userId,
                System.Text.Json.JsonElement arguments) => GeneratedTool(name, scope, pat, id, userId, arguments);
        }
        """;

    private static readonly Dictionary<string, Type> Hosts = [];

    internal static string McpTool(string name) => "[McpTool(\"" + name + "\", Description = \"d\", "
        + "Mask = \"Thing not found or access denied\", View = typeof(ThingView), Serialized = typeof(ThingJson))]";

    internal static string ReportController(string parameter) => string.Join("\n",
        "public sealed class ReportController",
        "{",
        McpTool("report.one"),
        "    public Task<Outcome<Thing>> One(" + parameter + ") =>",
        "        Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = \"ran\" }));",
        "}");

    internal static string McpSource(string space, string body, bool runner = false, string trailing = "") =>
        McpHeader + "namespace " + space + "\n{\n" + McpCommon + "\n" + body + (runner ? "\n" + McpRunner : "")
        + "\n}\n" + trailing;

    internal static string Broken(GeneratorCompileHarness.Outcome run) => string.Join(" | ", run.Output.GetDiagnostics()
        .Where(d => d.Severity == DiagnosticSeverity.Error
            || (d.Severity == DiagnosticSeverity.Warning && d.Id.StartsWith("CS8", StringComparison.Ordinal)))
        .Select(d => d.Id + " " + d.Location.GetLineSpan().StartLinePosition + " " + d.GetMessage()));

    internal static GeneratorCompileHarness.Outcome McpRun(
        string source, string assembly = "CollectionMcp", bool unique = true, params MetadataReference[] extra) =>
        McpRunOn(source, assembly, unique, [.. GeneratorCompileHarness.ShippedReferences(), .. extra]);

    internal static GeneratorCompileHarness.Outcome McpRunOn(
        string source, string assembly, bool unique, MetadataReference[] references) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(assembly, source, references, uniqueName: unique),
            new McpToolGenerator(), new ValidationGenerator());

    internal static MetadataReference[] PackReferences()
    {
        var packs = Path.Combine(
            Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..")), "packs");
        var collections = Directory.EnumerateFiles(packs, "System.Collections.dll", SearchOption.AllDirectories)
            .Where(path => path.Contains("Microsoft.NETCore.App.Ref", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).Last();
        return
        [
            .. Directory.EnumerateFiles(Path.GetDirectoryName(collections)!, "*.dll")
                .Concat(new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.JsonLite.Runtime.dll" }
                    .Select(name => Path.Combine(AppContext.BaseDirectory, name)))
                .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path)),
        ];
    }

    internal static JsonElement McpCall(string source, string space, string tool, string arguments)
    {
        Type host;
        lock (Hosts)
        {
            if (!Hosts.TryGetValue(source, out host!))
            {
                var run = McpRun(source);
                EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
                Assert.Equal("", Broken(run));
                Hosts[source] = host = GeneratorCompileHarness.EmitAndLoad(run).GetType(space + ".FixtureHost")!;
            }
        }
        var caller = Guid.NewGuid();
        var started = host.GetMethod("Run")!.Invoke(Activator.CreateInstance(host),
            [tool, null, new McpCaller(caller.ToString()), "1", caller, Element(arguments)]);
        using var answer = JsonDocument.Parse(((Task<string>)started!).GetAwaiter().GetResult());
        return answer.RootElement.GetProperty("result").Clone();
    }

    internal static JsonElement Element(string json)
    {
        using var parsed = JsonDocument.Parse(json);
        return parsed.RootElement.Clone();
    }

    internal static string McpText(JsonElement result) =>
        result.GetProperty("content")[0].GetProperty("text").GetString()!;

    internal static string Delivery(string list) => McpSource("FxDeliver", string.Join("\n",
        "public sealed record Bag(" + list + "? Items = null);",
        "public sealed class ReportController",
        "{",
        "    private static Task<Outcome<Thing>> Seen(" + list + "? items) => Task.FromResult(Outcome<Thing>.Ok(",
        "        new Thing { Seen = string.Join(\";\", (items ?? []).Select(x => x?.ToString())) }));",
        McpTool("report.one"),
        "    public Task<Outcome<Thing>> One(Bag body) => Seen(body.Items);",
        McpTool("report.two"),
        "    public Task<Outcome<Thing>> Two(" + list + "? items = null) => Seen(items);",
        "}"), true, ShopLine + HostCollections);

    internal const string ShopLine = "namespace System.Shop { public sealed record Line(string? Name = null); }\n";

    internal const string HostCollections = """
        namespace FxHost
        {
            using System;
            using System.Collections;
            using System.Collections.Generic;
            using System.Linq;

            public sealed record Doc(string Name) : IEnumerable<string>
            {
                public IEnumerator<string> GetEnumerator() { yield return Name; }
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
                public override string ToString() => Name;
            }

            public sealed record Sku(string Value) : IEnumerable<char>
            {
                public IEnumerator<char> GetEnumerator() => Value.GetEnumerator();
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
                public override string ToString() => Value;
            }

            public sealed class Code : IEnumerable<char>
            {
                public Code(string value) { Value = value; }
                public string Value { get; }
                public IEnumerator<char> GetEnumerator() => Value.GetEnumerator();
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
                public override string ToString() => Value;
            }

            public sealed class Labelled : List<string>
            {
                public Labelled(string name) { Name = name; }
                public string Name { get; }
                public override string ToString() => Name;
            }

            public sealed class Money : IEnumerable
            {
                public Money(double amount) { Amount = amount; }
                public double Amount { get; }
                public IEnumerator GetEnumerator() { yield return Amount; }
                public override string ToString() => Amount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            public sealed record Span2(int X, int Y) : IReadOnlyCollection<int>
            {
                public int Count => 2;
                public IEnumerator<int> GetEnumerator() { yield return X; yield return Y; }
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
                public override string ToString() => $"X = {X}, Y = {Y}";
            }

            public sealed record Outer(string Id, List<Doc> Docs)
            {
                public override string ToString() => Id + ":" + string.Join(",", Docs.Select(d => d.Name));
            }
        }
        """;
}
