using Neemle.ApiLite.Generator;
using Xunit;
using Xunit.Abstractions;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

public sealed class QaApil273Probe(ITestOutputHelper output)
{
    private void Show(string label, string declarations, string assembly = "Shop.Orders")
    {
        var compilation = Compile(declarations, assembly);
        output.WriteLine("=== " + label);
        foreach (var error in compilation.GetDiagnostics()
                     .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Take(5))
            output.WriteLine("COMPILE " + error.Id + " " + error.GetMessage());
        var run = Driver(compilation).GetRunResult();
        foreach (var failed in run.Results.Where(r => r.Exception is not null))
            output.WriteLine("CRASH " + failed.Exception);
        foreach (var error in Errors(compilation)) output.WriteLine("DIAG " + error);
        foreach (var scope in Operations(compilation).GroupBy(o => o.Protocol + " " + o.Scope))
        {
            output.WriteLine("SCOPE " + scope.Key);
            foreach (var one in scope)
            {
                output.WriteLine("  OP " + one.Name + " service=" + one.Owner.Name + " ns=" + one.Owner.Namespace
                    + " request=" + one.Request + " response=" + one.Response + " action=" + one.SoapAction);
                var contents = ProtocolContents.Of(one);
                output.WriteLine("    FIELDS " + string.Join(", ",
                    contents.Fields.Select(f => f.Message.Replace("global::", "") + ":" + f.Name)));
            }

            foreach (var entry in ProtocolScopeNames.Of([.. scope]).Where(e => e.Shared)
                         .Select(e => e.Name + " <- " + e.Owner).Distinct())
                output.WriteLine("  NAME " + entry);
        }
    }

    private static string Get(string member) => "[Grpc] [Soap] [Get(\"\")] public " + member + " => null!;\n";

    [Fact]
    public void Inherited_type_on_both_sides()
    {
        Show("class with a base class, list body and list result", """
            public class Entity { public Guid Id { get; set; } }
            public sealed class Line : Entity { public string Sku { get; set; } = ""; }
            """ + Controller("LinesController", """
            [Grpc] [Soap] [Put("")] public Task<Outcome<List<Line>>> Save(List<Line> lines) => null!;
            """));
        Show("record with a base record", """
            public record Entity(Guid Id);
            public sealed record Line(Guid Id, string Sku) : Entity(Id);
            """ + Controller("LinesController", """
            [Grpc] [Soap] [Put("")] public Task<Outcome<List<Line>>> Save(List<Line> lines) => null!;
            """));
        Show("no base class", """
            public sealed class Line { public Guid Id { get; set; } public string Sku { get; set; } = ""; }
            """ + Controller("LinesController", """
            [Grpc] [Soap] [Put("")] public Task<Outcome<List<Line>>> Save(List<Line> lines) => null!;
            """));
    }

    [Fact]
    public void Generic_envelopes()
    {
        const string Types = """
            public record Page<T>(List<T> Items);
            public sealed record User(string Name);
            public sealed record Order(string Id);
            public sealed record OrderPage(List<Order> Items) : Page<Order>(Items);
            """;
        Show("two closings, two controllers, one package", Types
            + Controller("UsersController", Get("Task<Outcome<Page<User>>> List()"))
            + Controller("OrdersController", Get("Task<Outcome<Page<Order>>> List()")));
        Show("way out: own gRPC package", Types
            + Controller("UsersController", Get("Task<Outcome<Page<User>>> List()"), "[GrpcService(\"shop.users\")]")
            + Controller("OrdersController", Get("Task<Outcome<Page<Order>>> List()")));
        Show("way out: a named subclass", Types
            + Controller("UsersController", Get("Task<Outcome<Page<User>>> List()"))
            + Controller("OrdersController", Get("Task<Outcome<OrderPage>> List()").Replace("Outcome<OrderPage>",
                "Outcome<List<OrderPage>>")));
        Show("nullable and non-nullable closing of one type", """
            public sealed record Box<T>(T Value);
            public sealed record User(string Name);
            """ + Controller("UsersController", """
            [Grpc] [Soap] [Get("")] public Task<Outcome<List<Box<User>>>> All() => null!;
            [Grpc] [Soap] [Get("find")] public Task<Outcome<List<Box<User?>>>> Find() => null!;
            """));
    }

    [Fact]
    public void Envelopes_held_by_one_type()
    {
        Show("a DTO holding two closings of one generic", """
            public record Page<T>(List<T> Items);
            public sealed record User(string Name);
            public sealed record Order(string Id);
            public sealed record Dashboard(Page<User> Users, Page<Order> Orders);
            """ + Controller("DashboardController", Get("Task<Outcome<Dashboard>> Read()")));
        Show("inherited type beside a declared <Name>Input", """
            public class Entity { public Guid Id { get; set; } }
            public sealed class Line : Entity { public string Sku { get; set; } = ""; }
            public sealed record LineInput(string Code);
            """ + Controller("LinesController", """
            [Grpc] [Put("")] public Task<Outcome<List<Line>>> Save(List<Line> lines) => null!;
            [Grpc] [Get("")] public Task<Outcome<List<LineInput>>> Inputs() => null!;
            """));
    }

    [Fact]
    public void Given_names()
    {
        Show("named arguments and constants", """
            public static class Names { public const string Op = "Renamed"; }
            public sealed record Row(string Id);
            """ + Controller("OrdersController", """
            [Grpc(Names.Op)] [Soap(operation: "Renamed")] [Get("")] public Task<Outcome<Row>> Read() => null!;
            """, "[GrpcService(name: \"Shipping\")]\n[SoapService(name: \"Billing\")]"));
        Show("package and namespace only", """
            public sealed record Row(string Id);
            """ + Controller("OrdersController", Get("Task<Outcome<Row>> Read()"),
            "[GrpcService(\"acme.v1\")]\n[SoapService(\"http://acme.test/orders\")]"));
        Show("assembly with a dash", Controller("OrdersController", Get("Task<Outcome<string>> Read()")),
            "My-Shop.Orders");
        Show("two services of one name in two gRPC packages",
            "namespace A { " + Controller("OrdersController", Get("Task<Outcome<string>> Read()"),
                "[GrpcService(\"a\")]") + " }\n"
            + "namespace B { " + Controller("OrdersController", Get("Task<Outcome<string>> Find()"),
                "[GrpcService(\"b\")]") + " }");
        Show("two SOAP services share one given namespace",
            Controller("OrdersController", Get("Task<Outcome<string>> Read()"), "[SoapService(\"urn:shop\")]")
            + Controller("ItemsController", Get("Task<Outcome<string>> Read()"), "[SoapService(\"urn:shop\")]"));
    }

    [Fact]
    public void Field_names()
    {
        Show("route token and body member differ only in case", """
            public sealed record Body(string OrderId, string Note);
            """ + Controller("OrdersController", """
            [Grpc] [Soap] [Post("{orderid}")] public Task<Outcome<string>> Add(string orderid, Body body) => null!;
            """));
        Show("route id and body Id", """
            public sealed record Body(Guid Id, string Note);
            """ + Controller("OrdersController", """
            [Grpc] [Soap] [Put("{id}")] public Task<Outcome<string>> Change(Guid id, Body body) => null!;
            """));
        Show("underscore id beside id", """
            public sealed record Doc([property: JsonPropertyName("_id")] string Key, string Id);
            """ + Controller("DocsController", Get("Task<Outcome<Doc>> Read()")));
        Show("two members differ only in case", """
            public sealed record Row([property: JsonPropertyName("userid")] string A,
                [property: JsonPropertyName("userId")] string B);
            """ + Controller("RowsController", Get("Task<Outcome<Row>> Read()")));
        Show("hyphen and dollar names", """
            public sealed record Row([property: JsonPropertyName("content-type")] string A,
                [property: JsonPropertyName("$type")] string B);
            """ + Controller("RowsController", Get("Task<Outcome<Row>> Read()")));
    }

    [Fact]
    public void Signatures()
    {
        Show("typed results union", Controller("OrdersController", Get(
            "Task<Microsoft.AspNetCore.Http.HttpResults.Results<Microsoft.AspNetCore.Http.HttpResults.Ok<string>, "
            + "Microsoft.AspNetCore.Http.HttpResults.NotFound>> Read()")));
        Show("ValueTask of IResult", Controller("OrdersController",
            "[Grpc] [Soap] [Get(\"\")] public ValueTask<IResult> Read() => default;\n"));
        Show("stream", Controller("OrdersController", Get("IAsyncEnumerable<string> Read()")));
        Show("stream in Outcome", Controller("OrdersController", Get("Task<Outcome<IAsyncEnumerable<string>>> Read()")));
        Show("Stream body", Controller("OrdersController",
            "[Grpc] [Post(\"\")] public Task<Outcome<string>> Add(System.IO.Stream body) => null!;\n"));
        Show("KeyValuePair result", Controller("OrdersController",
            Get("Task<Outcome<List<KeyValuePair<string, int>>>> Read()")));
        Show("HttpContext and CancellationToken", Controller("OrdersController", Get(
            "Task<Outcome<string>> Read(CancellationToken token, HttpContext http)")));
    }
}
