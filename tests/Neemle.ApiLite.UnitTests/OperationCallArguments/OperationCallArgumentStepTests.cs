using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ArgumentRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallArgumentStepTests
{
    private static readonly string[] Controllers =
        ["RoutesController", "QueriesController", "LimitsController", "CallersController", "GuardedController"];

    [Fact(DisplayName = "[APIL-240 AC5] every argument step of the REST wrapper, listed from the generator's model, "
        + "is in the operation call")]
    public async Task Every_argument_step_is_in_the_call()
    {
        var rules = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (name, action) in Actions())
        {
            var valid = ArgumentCases.Of(name);
            Assert.Equal(valid.Route, action.Route);
            await Same(valid, CallStatus.Ok);
            if (action.Params.Any(x => x.Kind == "abort"))
            {
                rules.Add("abort");
                await Token(valid);
            }

            foreach (var (rule, broken) in action.Params.SelectMany(p => ArgumentProbes.Of(valid, p)))
            {
                rules.Add(rule);
                await Same(broken, rule == "omitted" ? CallStatus.Ok : CallStatus.BadRequest);
            }
        }

        Assert.Equal(
            ["Format", "MaxLength", "Maximum", "MinLength", "Minimum", "Single", "Values", "abort", "dated",
                "finite", "omitted", "padded", "parser", "repeated", "required", "subject"],
            rules.ToArray());
    }

    [Fact(DisplayName = "[APIL-240 AC5] every kind of argument the generator knows is listed: a new one fails here")]
    public void Every_kind_of_argument_is_listed()
    {
        var bound = Actions().SelectMany(x => x.Action.Params).Select(x => x.Kind).Distinct().Order();

        Assert.Equal(["abort", "current", "pat", "query", "route"], bound);
        Assert.Equal(
            ["Current", "Pat", "Context", "Token", "Route", "Query", "Body"], Enum.GetNames<ParameterRole>());
    }

    private static async Task Token(ArgumentRequest request)
    {
        using var source = new CancellationTokenSource();

        var call = await Call(request, source.Token);

        Assert.Equal(source.Token, call.Token);
    }

    private static List<(string Name, ApiGenerator.Action Action)> Actions()
    {
        var compilation = Generated().Output;
        return
        [
            .. Controllers.SelectMany(name =>
                ApiGenerator.ReadController(compilation.GetTypeByMetadataName("Shop." + name)!).Actions
                    .Select(x => (name + "_" + x.Name, x))),
        ];
    }

    private static async Task Same(ArgumentRequest request, CallStatus status)
    {
        var rest = await Rest(request);
        var call = await Call(request);

        var told = request.Action + " " + string.Join("&", request.Values.Select(x => x.Name + "=" + x.Value));
        Assert.True(rest.Status == status, told + " on REST: " + rest.Status + " " + rest.Text);
        Assert.True(call.Status == status, told + " on the call: " + call.Status + " " + call.Text);
        Assert.Equal(rest.Text, call.Text);
        Assert.Equal(rest.Arguments, call.Arguments);
    }
}
