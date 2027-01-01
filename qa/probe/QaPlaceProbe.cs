using Neemle.ApiLite.Generator;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

public sealed class QaPlaceProbe(ITestOutputHelper output)
{
    private const string Types = """
        public abstract class Root { public Guid Id { get; set; } public abstract string Code { get; set; } }
        public class Middle : Root { public override string Code { get; set; } = ""; public virtual int N { get; set; } }
        public sealed class Line : Middle { public override int N { get; set; } public string Sku { get; set; } = ""; }
        public record Stamped(DateTimeOffset At);
        public sealed record Note(string Text, DateTimeOffset At) : Stamped(At) { public int Rank { get; init; } }
        public class Entity<TKey> { public TKey Key { get; set; } = default!; }
        public sealed class Item : Entity<Guid> { public string Name { get; set; } = ""; }
        public sealed partial class Split { public string First { get; set; } = ""; }
        public sealed partial class Split { public string Second { get; set; } = ""; }
        public sealed record Mixed(string A) { public int B { get; init; } public string C { get; init; } = ""; }
        public sealed record Pair(Line Line, Note Note, Item Item, Split Split, Mixed Mixed);
        """;

    [Fact]
    public void Places()
    {
        var compilation = WireShapeFixture.Compile(
            Types, "[Post(\"\")] public Task<Outcome<List<Pair>>> Save(List<Pair> pairs) => null!;");
        var shape = WireShapeFixture.Read(compilation, "Save");
        foreach (var (side, messages) in new[] { ("request", shape.Requests), ("result", shape.Results) })
        foreach (var message in messages)
            output.WriteLine("SHAPE " + message.Name + " " + side + " listed: "
                + string.Join(",", message.Members.Select(m => m.Name + ":" + m.Place)) + " | by place: "
                + string.Join(",", message.Members.OrderBy(m => m.Place).Select(m => m.Name)));
    }
}
