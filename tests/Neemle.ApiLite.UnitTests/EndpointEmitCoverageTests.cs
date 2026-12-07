using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the statements and expressions of the endpoint emission, rendered on their own as
// the body of a method and read as text: the two JSON paths and the two ways an outcome reports its status, the
// parser of a unique-violation clause and of a pragma, the query values of every type, the route values and the
// checks a parameter's documentation makes. What is asserted is the emitted C# the generator writes.
[Trait("Layer", "Unit")]
public sealed class EndpointEmitCoverageTests
{
    private static string Body(params CsStatement[] statements) =>
        GeneratorCompileHarness.Flat(Cs.Document().Class("T").Method(Cs.Void, "M").Static().Async()
            .Body(statements).End().End().Render());

    private static string Value(CsExpression expression) => Body(Cs.Var("x", expression));

    private const string Source = """
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        namespace J
        {
            public sealed class Item { public string? Name { get; set; } }
            [JsonSerializable(typeof(Item))] public sealed partial class Ctx : JsonSerializerContext { }
            [ApiController("items")]
            public sealed class Items
            {
                [Post("make")] public Task<Outcome<Item>> Make(Item body) => throw new System.NotImplementedException();
            }
        }
        namespace Alt
        {
            public sealed class Outcome<T> { }
        }
        """;

    private static string Endpoints(string source, params (string Key, string Value)[] properties) =>
        GeneratorCompileHarness.Flat(GeneratorCompileHarness.Run(
                GeneratorCompileHarness.Compile("Endpoints", source, GeneratorCompileHarness.ShippedReferences()),
                new BuildProperties(properties.ToDictionary(p => "build_property.ApiLite" + p.Key, p => p.Value)),
                new ApiGenerator())
            .Text("ApiLite.Endpoints.g.cs"));

    [Fact(DisplayName = "under the System.Text.Json path an outcome is written through the context, with its status "
                        + "when the outcome carries one")]
    public void The_stj_path_writes_through_the_context()
    {
        var held = Endpoints(Source, ("Json", "stj"));
        var plain = Endpoints(Source.Replace("Task<Outcome<Item>>", "Task<Alt.Outcome<Item>>"),
            ("Json", "stj"), ("Outcome", "Alt.Outcome<T>"));

        Assert.Contains("Results.Json(__v, global::J.Ctx.Default.Item, null, __o.OkStatusCode)", held);
        Assert.Contains("ReadFromJsonAsync(global::J.Ctx.Default.Item)", held);
        Assert.Contains("Results.Json(__v, global::J.Ctx.Default.Item)", plain);
        Assert.DoesNotContain("OkStatusCode", plain);
    }

    [Fact(DisplayName = "under the json.lite path an outcome is written as a JsonLiteResult, with its status when the "
                        + "outcome carries one, and the body is read by the codec")]
    public void The_jsonlite_path_writes_a_result()
    {
        var held = Endpoints(Source);
        var plain = Endpoints(Source.Replace("Task<Outcome<Item>>", "Task<Alt.Outcome<Item>>"),
            ("Outcome", "Alt.Outcome<T>"));

        Assert.Contains("new global::Neemle.ApiLite.JsonLiteResult<global::J.Item>(__v!, __o.OkStatusCode)", held);
        Assert.Contains("new global::Neemle.ApiLite.JsonLiteResult<global::J.Item>(__v!)", plain);
        Assert.Contains("ReadBodyAsync<global::J.Item>", held);
    }

    [Fact(DisplayName = "a unique-violation clause is read as one catch, and anything else is refused by name")]
    public void A_catch_clause_is_one_catch()
    {
        var caught = Body(Cs.Try(
            Cs.Body(Cs.Statement(Cs.Id("run").Call())),
            new Values<CsCatch>(new[] { EndpointEmit.Catch("catch (System.Exception)", Cs.Body()) })));

        Assert.Contains("catch (System.Exception)", caught);
        Assert.Contains("is not one catch clause", Assert.Throws<InvalidOperationException>(
            () => EndpointEmit.Catch("catch (A) { } catch (B) { }", Cs.Body())).Message);
        Assert.Throws<InvalidOperationException>(() => EndpointEmit.Catch("nonsense", Cs.Body()));
    }

    [Fact(DisplayName = "a pragma is one directive, disabled or restored, and a warning that makes more is refused")]
    public void A_pragma_is_one_directive()
    {
        Assert.Contains(
            "#pragma warning disable CS8601", Body(EndpointEmit.PragmaWarning(DirectiveAction.Disable, "CS8601")));
        Assert.Contains(
            "#pragma warning restore CS8601", Body(EndpointEmit.PragmaWarning(DirectiveAction.Restore, "CS8601")));
        Assert.Contains("not one pragma directive", Assert.Throws<InvalidOperationException>(
            () => EndpointEmit.PragmaWarning(DirectiveAction.Disable, "CS1\nint x;")).Message);
    }

    [Theory(DisplayName = "a query value is read as its type: a list, a string, a guid, a bool, a number, a date, "
                          + "and as its own text for a type with no reader")]
    [InlineData("multi", "ToList")]
    [InlineData("string", "TryGetValue")]
    [InlineData("guid", "System.Guid.TryParse")]
    [InlineData("bool", "System.Boolean.TryParse")]
    [InlineData("int", "System.Int32.TryParse")]
    [InlineData("long", "System.Int64.TryParse")]
    [InlineData("double", "System.Double.TryParse")]
    [InlineData("float", "System.Single.TryParse")]
    [InlineData("decimal", "System.Decimal.TryParse")]
    [InlineData("datetime", "System.DateTime.TryParse")]
    [InlineData("dateonly", "System.DateOnly.TryParse")]
    [InlineData("unheard-of", "ctx.Request.Query[\"p\"].ToString()")]
    public void A_query_value_is_read_by_its_type(string type, string expected) =>
        Assert.Contains(expected, Value(EndpointEmit.QueryValue("p", type)));

    [Fact(DisplayName = "a query value that may be absent is read once, and one that is required is refused when "
                        + "it is not there, naming its type")]
    public void A_required_query_value_is_refused_when_absent()
    {
        var optional = Body(EndpointEmit.Query("p", "int", false).ToArray());
        var required = Body(EndpointEmit.Query("p", "int", true).ToArray());
        var requiredText = Body(EndpointEmit.Query("p", "string", true).ToArray());

        Assert.DoesNotContain("__q_p", optional);
        Assert.Contains("query parameter 'p' is required and must be a valid int", required);
        Assert.Contains("var p = __q_p.Value;", required);
        Assert.Contains("query parameter 'p' is required", requiredText);
        Assert.DoesNotContain("must be a valid", requiredText);
        Assert.Contains("var p = __q_p;", requiredText);
    }

    [Theory(DisplayName = "a route value is the tenant or scope the hook stamped, a guid parsed, an optional guid "
                          + "tried, or the text of the route")]
    [InlineData("tenantId", "System.Guid", true, false, "TenantId")]
    [InlineData("tenantId", "System.Guid", false, false, "Guid.Parse")]
    [InlineData("scopeId", "System.Guid", false, true, "ScopeId")]
    [InlineData("scopeId", "System.Guid", false, false, "Guid.Parse")]
    [InlineData("other", "System.Guid?", true, true, "TryParse")]
    [InlineData("plain", "string", true, true, "ctx.Request.RouteValues")]
    public void A_route_value_is_read_by_its_type(string name, string type, bool tenant, bool scope, string expected) =>
        Assert.Contains(expected, Value(EndpointEmit.RouteParam(ApiLiteBindings.Default, name, type, tenant, scope)));

    [Theory(DisplayName = "a display string of a type is read as the type it spells, and one it cannot read is kept "
                          + "whole under the global namespace")]
    [InlineData("string", "string")]
    [InlineData("A.B", "global::A.B")]
    [InlineData("A.B<int, C.D>", "global::A.B<int, C.D>")]
    [InlineData("A.B<C<D>>", "global::A.B<C<D>>")]
    [InlineData("int?", "int?")]
    [InlineData("A.B[]", "global::A.B[]")]
    [InlineData("A.B[,]", "global::A.B[,]")]
    public void A_display_string_is_a_type(string display, string expected) =>
        Assert.Equal($"public {expected} F;", Field(EndpointEmit.GlobalType(display)));

    [Theory(DisplayName = "a display string that is not one type is kept whole")]
    [InlineData("", "global::")]
    [InlineData("A<", "global::A<")]
    [InlineData("A<B", "global::A<B")]
    [InlineData("A<B C>", "global::A<B C>")]
    [InlineData("A[", "global::A[")]
    [InlineData("A[,", "global::A[,")]
    [InlineData("(int, string)", "global::(int, string)")]
    [InlineData("A.B C", "global::A.B C")]
    [InlineData("A>", "global::A>")]
    [InlineData("A]", "global::A]")]
    [InlineData("A)", "global::A)")]
    [InlineData("A,B", "global::A,B")]
    [InlineData("A?[", "global::A?[")]
    public void A_display_string_that_is_no_type_is_kept_whole(string display, string name) =>
        Assert.Equal(name, EndpointEmit.GlobalType(display).Name);

    private static readonly ApiParamDoc NoConstraint =
        new("d", [], null, null, null, null, null, null, null, false);

    [Fact(DisplayName = "a parameter's documentation writes one refusal per bound it declares, in the order format, "
                        + "values, shortest, longest, least, most, and none when it declares none")]
    public void Each_declared_bound_is_a_refusal()
    {
        var doc = NoConstraint with
        {
            Format = "uuid", Values = ["a", "b"], MinLength = 2, MaxLength = 5, Minimum = 1, Maximum = 9,
        };

        var text = Body(EndpointEmit.Checks("p", "route", null, true, doc).ToArray());

        Assert.Contains("p must be a UUID", text);
        Assert.Contains("p must be one of: a, b", text);
        Assert.Contains("p must be at least 2 characters", text);
        Assert.Contains("p must be at most 5 characters", text);
        Assert.Contains("p must be at least 1", text);
        Assert.Contains("p must be at most 9", text);
        Assert.Empty(EndpointEmit.Checks("p", "route", null, true, NoConstraint));
        Assert.Empty(EndpointEmit.Checks("p", "route", null, true, null));
    }

    [Theory(DisplayName = "a bound only on the longest, or only on the most, writes that refusal alone")]
    [InlineData(5, null, "p must be at most 5 characters")]
    [InlineData(null, 9, "p must be at most 9")]
    public void A_single_bound_is_a_single_refusal(int? length, int? most, string expected)
    {
        var doc = NoConstraint with { MaxLength = length, Maximum = most };

        var text = Body(EndpointEmit.Checks("p", "route", null, true, doc).ToArray());

        Assert.Contains(expected, text);
        Assert.Equal(1, text.Split("must be").Length - 1);
    }

    [Fact(DisplayName = "a body is read through a codec without any map to check when none is given")]
    public void A_body_without_maps_checks_no_map()
    {
        var plain = Body(EndpointEmit.JsonBody("A.B", "body", null, "B", false).ToArray());
        var checkedMap = Body(EndpointEmit.JsonBody(
            "A.B", "body", null, "B", false,
            maps: [new EndpointEmit.MapValueCheck("Bag", "bag", false, true)]).ToArray());

        Assert.DoesNotContain("ConfiguredMapBody", plain);
        Assert.Contains("ConfiguredMapBody", checkedMap);
    }

    private static string Field(CsType type) =>
        GeneratorCompileHarness.Flat(Cs.Document().Class("T").Field(type, "F").Public().End().End().Render())
            .Split('{')[1].Replace("}", "").Trim();
}
