using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): an [ApiParam] that no surface reads is APILITE011, with the reason it is not read.
// One declaration to a row: a parameter of something that is no method, of a type that is no controller, of a method
// that is no action, and of the parameters a caller never sends (the user, the token, the request itself); and the
// declarations that are read, which are not reported.
[Trait("Layer", "Unit")]
public sealed class ApiParamInertTests
{
    private const string Header = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        namespace P
        {
            public sealed class Plain
            {
                public string this[[ApiParam("which")] int i] => "";
                public void M([ApiParam("d")] string a) { }
            }
            public delegate void Callback([ApiParam("d")] string a);
            [ApiController("things")]
            public sealed class C
            {

        """;

    private const string Footer = "\n    }\n}\n";

    private static string[] Reasons(string member)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "Inert", Header + member + Footer, GeneratorCompileHarness.LoadedAssemblyReferences()),
            new ApiGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        return [.. run.Diagnostics.Where(d => d.Id is "APILITE011" or "APILITE012").Select(d => d.GetMessage())];
    }

    [Fact(DisplayName = "a parameter of an indexer, of a plain class's method and of a delegate is APILITE011")]
    public void A_parameter_that_is_not_of_a_controller_action_is_inert()
    {
        var reasons = Reasons("");

        Assert.Contains(reasons, r => r.Contains("it is not a parameter of a method", StringComparison.Ordinal));
        Assert.Contains(reasons, r =>
            r.Contains("the declaring type carries no [ApiController]", StringComparison.Ordinal));
        Assert.Equal(3, reasons.Length);
    }

    [Theory(DisplayName = "an [ApiParam] on a parameter a caller never sends, or on a method that is no action, "
                          + "says why it is inert")]
    [InlineData("[Get(\"x\")] public Task A([CurrentUser][ApiParam(\"d\")] Guid user) => Task.CompletedTask;",
        "a [CurrentUser] parameter is supplied")]
    [InlineData("[Get(\"x\")] public Task A([CurrentPat][ApiParam(\"d\")] string? pat) => Task.CompletedTask;",
        "a [CurrentPat] parameter is the token")]
    [InlineData("[Get(\"x\")] public Task A([ApiParam(\"d\")] HttpContext context) => Task.CompletedTask;",
        "an HttpContext parameter is the request itself")]
    [InlineData("public Task A([ApiParam(\"d\")] string a) => Task.CompletedTask;",
        "carries no [Get]/[Post]/[Put]/[Delete] route attribute and no [McpTool]")]
    public void An_inert_parameter_says_why(string member, string reason)
    {
        var reasons = Reasons(member);

        Assert.Contains(reasons, r => r.Contains(reason, StringComparison.Ordinal));
        Assert.Equal(Reasons("").Length + 1, reasons.Length);
    }

    [Theory(DisplayName = "an [ApiParam] that is read is not reported: a route value, a query value, a body, and a "
                          + "parameter of a tool")]
    [InlineData("[Get(\"x/{id}\")] public Task A([ApiParam(\"d\")] string id) => Task.CompletedTask;")]
    [InlineData("[Get(\"x\")] public Task A([ApiParam(\"d\")] string q) => Task.CompletedTask;")]
    [InlineData("[Get(null!)] public Task A([ApiParam(\"d\")] string q) => Task.CompletedTask;")]
    [InlineData("[McpTool(\"t\")] public Task A([ApiParam(\"d\")] string q) => Task.CompletedTask;")]
    public void A_read_parameter_is_not_inert(string member) =>
        Assert.Equal(Reasons("").Length, Reasons(member).Length);
}
