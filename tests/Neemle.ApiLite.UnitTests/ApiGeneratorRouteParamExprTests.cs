using Neemle.ApiLite.Generator;
using Neemle.CSharpComposer;
using Xunit;

namespace Neemle.ApiLite.Tests;

public class ApiGeneratorRouteParamExprTests
{
    private static string Bound(string name, string? type, bool required = true) =>
        System.Text.RegularExpressions.Regex.Replace(
            Cs.Document().Class("C").Method(Cs.Void, "M").Static().Async()
                .Body(RouteBinding.Bind(name, type, required).ToArray()).End().End().Render()
                .Split("{", 3)[2], @"\s+", "");

    private static string[] Steps(string name) =>
    [
        $"var__rv_{name}=global::System.Guid.TryParse(ctx.Request.RouteValues[\"{name}\"]?.ToString()??\"\","
        + $"outvar__rt_{name})?__rt_{name}:(global::System.Guid?)null;",
        $"if(__rv_{name}isnull){{awaitResults.Text(",
        $"routeparameter'{name}'mustbeavalidguid",
        ",\"application/json\",null,400).ExecuteAsync(ctx);return;}",
        $"var{name}=__rv_{name}.Value;",
    ];

    private static void InOrder(string text, string[] steps)
    {
        var at = 0;
        foreach (var step in steps)
        {
            var found = text.IndexOf(step, at, StringComparison.Ordinal);
            Assert.True(found >= 0, step + " is not in order in " + text);
            at = found + step.Length;
        }
    }

    [Theory]
    [InlineData("tenantId")]
    [InlineData("scopeId")]
    public void Falls_back_to_the_route_value_when_the_hook_did_not_run_for_this_token(string paramName)
    {
        InOrder(Bound(paramName, "guid"), Steps(paramName));
    }

    [Fact]
    public void Unrelated_param_name_is_never_redirected_to_RequestFacts_even_if_a_hook_ran()
    {
        InOrder(Bound("id", "guid"), Steps("id"));
        Assert.DoesNotContain("RequestFacts", Bound("id", "guid"));
    }

    [Theory]
    [InlineData("tenantId")]
    [InlineData("scopeId")]
    public void Non_Guid_typed_param_keeps_the_plain_route_string_value(string paramName)
    {
        Assert.StartsWith($"var{paramName}=ctx.Request.RouteValues[\"{paramName}\"]?.ToString()??\"\";",
            Bound(paramName, "string"));
        Assert.DoesNotContain("TryParse", Bound(paramName, "string"));
    }
}
