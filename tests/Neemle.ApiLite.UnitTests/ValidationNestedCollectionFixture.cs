using System.Reflection;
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

    internal static object Line(Assembly assembly, string? name, string? code = "ok") =>
        New(assembly, "Line", ("Name", name), ("Code", code));

    internal static object Plain(Assembly assembly, string? name) => New(assembly, "Plain", ("Name", name));

    internal static object Items(Assembly assembly, string container, string element, params object?[] items)
    {
        var type = assembly.GetType("Probe." + element)!;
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

    internal const string Delivery = """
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
