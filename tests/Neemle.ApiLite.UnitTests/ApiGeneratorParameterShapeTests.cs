using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the parameter shapes ApiGenerator classifies and the declarations it reports on that
// ApiGeneratorDiagnosticMatrixTests leaves out: each validation attribute on an action parameter, each verb an
// [ApiParam] is read on, a body that is no named type, a [CurrentUser] that is no Guid, a [CurrentPat] that is no
// reference type, and a body reported once per route however many verbs the route has.
[Trait("Layer", "Unit")]
public sealed class ApiGeneratorParameterShapeTests
{
    private const string Header = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;
        namespace A
        {
            public sealed class Body { [Required] public string? Name { get; set; } }
            public sealed class Wrapped<T>
            {
                [Required] public string? Name { get; set; }
                public T? Value { get; set; }
            }
            public sealed class OnlySkipped { [Required] public string? Name { private get; set; } }
            public sealed class Bare<T> { public string? Name { get; set; } public T? Value { get; set; } }
            [ApiController("things")]
            public sealed class C
            {

        """;

    private const string Footer = "\n    }\n}\n";

    private static GeneratorCompileHarness.Outcome Run(string member) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "Shapes", Header + member + Footer, GeneratorCompileHarness.ShippedReferences()),
            new ApiGenerator());

    private static string[] Ids(string member)
    {
        var run = Run(member);
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        return [.. run.Diagnostics.Select(d => d.Id).Where(i => i.StartsWith("APILITE", StringComparison.Ordinal))
            .Distinct().Order(StringComparer.Ordinal)];
    }

    [Theory(DisplayName = "each of the four validation attributes on an action parameter is APILITE006: none is read "
                          + "there")]
    [InlineData("[MinLength(1)] string x")]
    [InlineData("[MaxLength(1)] string x")]
    [InlineData("[Email] string x")]
    [InlineData("[Required] string x")]
    public void A_validation_attribute_on_a_parameter_is_inert(string parameter)
    {
        Assert.Equal(["APILITE006"], Ids($"[Get(\"v\")] public Task A({parameter}) => Task.CompletedTask;"));
    }

    [Theory(DisplayName = "an [ApiParam] is read on a route of every verb: a Put and a Delete publish it as a Get and "
                          + "a Post do")]
    [InlineData("Get")]
    [InlineData("Post")]
    [InlineData("Put")]
    [InlineData("Delete")]
    public void An_api_param_is_read_on_every_verb(string verb)
    {
        Assert.Empty(Ids($"[{verb}(\"x\")] public Task A([ApiParam(\"what\")] string a) => Task.CompletedTask;"));
    }

    [Fact(DisplayName = "a [CurrentPat] that is a value type is not nullable, so it is APILITE016 as a string is")]
    public void A_value_type_pat_is_not_nullable()
    {
        Assert.Equal(["APILITE016"], Ids("[Get(\"p\")] public Task A([CurrentPat] int pat) => Task.CompletedTask;"));
    }

    [Fact(DisplayName = "a [CurrentUser] that is a Guid is parsed from the authenticated user, one of another type is "
                        + "passed as it is")]
    public void The_current_user_is_parsed_only_for_a_guid()
    {
        string Text(string type) => GeneratorCompileHarness.Flat(Run(
            $"[Authorize][Get(\"u\")] public Task A([CurrentUser] {type} user) => Task.CompletedTask;")
            .Text("ApiLite.Endpoints.g.cs"));

        Assert.Contains("global::System.Guid.Parse(__uid)", Text("Guid"));
        var other = Text("string");
        Assert.DoesNotContain("Guid.Parse", other);
        Assert.Contains("__uid", other);
    }

    [Fact(DisplayName = "an array body is bound and called with, and is checked by no validator")]
    public void An_array_body_is_bound_unvalidated()
    {
        var run = Run("[Post(\"many\")] public Task A(Body[] items) => Task.CompletedTask;");

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        var text = GeneratorCompileHarness.Flat(run.Text("ApiLite.Endpoints.g.cs"));
        Assert.Contains("many", text);
        Assert.Contains("items", text);
        Assert.DoesNotContain(run.Diagnostics, d => d.Id is "APILITE030" or "APILITE006");
    }

    [Fact(DisplayName = "a nullable array body is bound the same way")]
    public void A_nullable_array_body_is_bound()
    {
        Assert.Empty(Ids("[Post(\"many\")] public Task A(Body[]? items) => Task.CompletedTask;"));
    }

    private static int Reports(string member) =>
        Run(member).Diagnostics.Count(d => d.Id == "APILITE030");

    [Fact(DisplayName = "a body no validator checks is reported once for a route however many verbs it has, and once "
                        + "for each route")]
    public void An_unchecked_body_is_reported_once_per_route()
    {
        Assert.Equal(1, Reports("[Post(\"x\")][Put(\"x\")] public Task A(Wrapped<int> body) => Task.CompletedTask;"));
        Assert.Equal(2, Reports("[Post(\"x\")][Put(\"y\")] public Task A(Wrapped<int> body) => Task.CompletedTask;"));
    }

    [Fact(DisplayName = "a generic body with no rule is not reported, a body with a validator is not either")]
    public void A_body_without_rules_or_with_a_validator_is_not_reported()
    {
        Assert.Equal(0, Reports("[Post(\"x\")] public Task A(Bare<int> body) => Task.CompletedTask;"));
        Assert.Equal(0, Reports("[Post(\"x\")] public Task A(Body body) => Task.CompletedTask;"));
        Assert.Equal(0, Reports("[Post(\"x\")] public Task A(Wrapped<int>[] body) => Task.CompletedTask;"));
    }

    [Fact(DisplayName = "a body whose only rule is on a property the validator cannot read is reported as that, with "
                        + "APILITE032, and not as a body with no validator")]
    public void A_body_with_only_skipped_rules_is_not_an_unchecked_body()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "Skipped", Header + "[Post(\"x\")] public Task A(OnlySkipped body) => Task.CompletedTask;" + Footer,
                GeneratorCompileHarness.ShippedReferences()),
            new ApiGenerator(), new ValidationGenerator());

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "APILITE030");
        Assert.Single(run.Diagnostics, d => d.Id == "APILITE032");
    }
}
