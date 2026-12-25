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
}
