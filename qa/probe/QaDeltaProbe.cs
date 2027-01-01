using Neemle.ApiLite.Generator;
using Xunit;
using Xunit.Abstractions;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

public sealed class QaDeltaProbe(ITestOutputHelper output)
{
    private void Show(string label, string declarations)
    {
        var compilation = Compile(declarations);
        output.WriteLine("NAMES === " + label);
        foreach (var failed in Driver(compilation).GetRunResult().Results.Where(r => r.Exception is not null))
            output.WriteLine("NAMES CRASH " + failed.Exception);
        foreach (var error in Errors(compilation)) output.WriteLine("NAMES DIAG " + error);
        foreach (var protocol in new[] { "gRPC", "SOAP" })
            output.WriteLine("NAMES " + protocol + " types: " + string.Join(" | ", Names(compilation, protocol)
                .Where(line => line.Contains(": the type", StringComparison.Ordinal)
                    || line.Contains(": the request side", StringComparison.Ordinal))));
    }

    private static string Both(string type, string controller = "ShopController") => Controller(controller,
        "[Grpc] [Soap] [Post(\"\")] public Task<Outcome<List<" + type + ">>> Add(List<" + type + "> all) => null!;");

    private static string Read(string type) => Controller("ShopController",
        "[Grpc] [Soap] [Get(\"\")] public Task<Outcome<" + type + ">> Read() => null!;");

    [Fact]
    public void Inherited_types_with_equal_members()
    {
        Show("class base", """
            public class Entity { public Guid Id { get; set; } }
            public sealed class Line : Entity { public string Sku { get; set; } = ""; }
            """ + Both("Line"));
        Show("record base", """
            public record Entity(Guid Id);
            public sealed record Line(Guid Id, string Sku) : Entity(Id);
            """ + Both("Line"));
        Show("generic base", """
            public class Entity<TKey> { public TKey Id { get; set; } = default!; }
            public sealed class Line : Entity<Guid> { public string Sku { get; set; } = ""; }
            """ + Both("Line"));
        Show("three levels, abstract and virtual overrides, positional record with a body member", """
            public abstract class Root { public Guid Id { get; set; } public abstract string Code { get; set; } }
            public class Middle : Root { public override string Code { get; set; } = ""; public virtual int N { get; set; } }
            public sealed class Line : Middle { public override int N { get; set; } public string Sku { get; set; } = ""; }
            public abstract record Stamped { public DateTimeOffset At { get; init; } }
            public sealed record Note(string Text) : Stamped { public int Rank { get; init; } }
            public sealed record Pair(Line Line, Note Note);
            """ + Both("Pair"));
        Show("a declared LineInput beside an inherited Line", """
            public class Entity { public Guid Id { get; set; } }
            public sealed class Line : Entity { public string Sku { get; set; } = ""; }
            public sealed record LineInput(string Code);
            """ + Both("Line") + Controller("OtherController",
            "[Grpc] [Soap] [Get(\"\")] public Task<Outcome<List<LineInput>>> Read() => null!;"));
    }

    [Fact]
    public void Real_member_differences()
    {
        Show("computed member on the base", """
            public class Entity { public Guid Id { get; set; } public string Shown => Id.ToString(); }
            public sealed class Line : Entity { public string Sku { get; set; } = ""; }
            """ + Both("Line"));
        Show("computed member on the derived, held by a type of equal members", """
            public class Entity { public Guid Id { get; set; } }
            public sealed class Line : Entity
            {
                public string Sku { get; set; } = "";
                public string Label => Sku + Id;
            }
            public sealed record Order(List<Line> Lines);
            """ + Both("Order"));
        Show("a member REST reads and never writes", """
            public class Entity { public Guid Id { get; set; } }
            public sealed class Line : Entity { public string Secret { private get; set; } = ""; }
            """ + Both("Line"));
    }

    [Fact]
    public void Ways_out()
    {
        const string Generic = """
            public record Page<T>(List<T> Items);
            public sealed record User(string Name);
            public sealed record Order(string Id);
            public sealed record OrderPage(List<Order> Items);

            """;
        Show("two closings in one type", Generic + "public sealed record Dash(Page<User> A, Page<Order> B);"
            + Read("Dash"));
        Show("two closings, a type of its own", Generic + "public sealed record Dash(Page<User> A, OrderPage B);"
            + Read("Dash"));
        Show("two types of one name", """
            namespace A { public sealed record Row(string Id); }
            namespace B { public sealed record Row(int Id); }
            public sealed record Dash(A.Row One, B.Row Two);
            """ + Read("Dash"));
        Show("type against response", "public sealed record ShopReadResponse(string Id);"
            + Read("List<ShopReadResponse>"));
        Show("type against service", "public sealed record Shop(string Id);" + Read("List<Shop>"));
        Show("two types that also take the request name", """
            namespace A { public sealed record ShopReadRequest(string Id); }
            namespace B { public sealed record ShopReadRequest(int Id); }
            public sealed record Dash(A.ShopReadRequest One, B.ShopReadRequest Two);
            """ + Read("Dash"));
        Show("two methods against one message name", Controller("UserGroupController",
            "[Grpc] [Get(\"\")] public Task<Outcome<string>> Get() => null!;")
            + Controller("UserController", "[Grpc] [Get(\"b\")] public Task<Outcome<string>> GroupGet() => null!;"));
    }
}
