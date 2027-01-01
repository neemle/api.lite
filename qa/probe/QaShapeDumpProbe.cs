using Neemle.ApiLite.Generator;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

public sealed class QaShapeDumpProbe(ITestOutputHelper output)
{
    private const string Types = """
        public enum Mode { A, B }
        public class Entity
        {
            [Neemle.ApiLite.Validation.Required] public string Key { get; set; } = "";
            public virtual string Tag { get; set; } = "";
            public string Stamp { get; set; } = "";
            public string Shown => Key;
        }
        public class Line : Entity
        {
            public string Sku { get; set; } = "";
            public override string Tag { get; set; } = "";
            public new int Stamp { get; set; }
            [JsonPropertyName("renamed")] public Mode? Mode { get; set; }
            [JsonIgnore] public string Hidden { get; set; } = "";
        }
        public record Base(Guid Id, int Count = 3);
        public sealed record Derived(Guid Id, int Count, List<Line> Lines, Dictionary<string, Line?> Map)
            : Base(Id, Count);
        public class Tree<T> { public T Value { get; set; } = default!; public List<Tree<T>> Kids { get; set; } = []; }
        """;

    private const string Actions = """
        [Post("a")] public Task<Outcome<List<Line>>> A(List<Line> lines) => null!;
        [Post("b")] public Task<Outcome<Derived>> B(Derived derived) => null!;
        [Post("c/{id}")] public Task<Outcome<Tree<Line>>> C(Guid id, int page, Tree<Derived> tree) => null!;
        [Post("d")] public Task<Outcome<Line?>> D(Line? line, Neemle.ApiLite.Optional<string> other) => null!;
        """;

    private static string Member(WireShape.Member member) => member.Name + " value=" + member.Value
        + " defaulted=" + member.Defaulted + " number=" + member.Number + " required=" + member.Required
        + " rules=" + string.Join(";", member.Rules.Select(rule => rule.Keyword + ":" + rule.Value));

    [Fact]
    public void Dump()
    {
        var compilation = WireShapeFixture.Compile(Types, Actions);
        foreach (var action in new[] { "A", "B", "C", "D" })
        {
            var shape = WireShapeFixture.Read(compilation, action);
            output.WriteLine("SHAPE === " + action + " result=" + shape.Result);
            foreach (var body in shape.Bodies) output.WriteLine("SHAPE body " + Member(body));
            foreach (var (side, messages) in new[] { ("request", shape.Requests), ("result", shape.Results) })
            foreach (var message in messages)
            foreach (var member in message.Members)
                output.WriteLine("SHAPE " + side + " " + message.Id + " " + message.Name + " " + Member(member));
            foreach (var one in shape.Enums)
                output.WriteLine("SHAPE enum " + one.Id + " " + string.Join(",", one.Members.Select(m => m.Name)));
            foreach (var reason in shape.Reasons) output.WriteLine("SHAPE reason " + reason);
        }
    }
}
