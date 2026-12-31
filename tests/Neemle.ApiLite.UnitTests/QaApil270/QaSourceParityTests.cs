using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

// QA APIL-270, throwaway (AC3): every shape of the matrix, each sent the same nasty texts through REST's endpoint and
// through the builder's statements over values that are not a request. The two answers must be equal.
public sealed class QaSourceParityTests(ITestOutputHelper told)
{
    private const string Id = "11111111-1111-1111-1111-111111111111";

    // null is a name not sent; '&' separates the texts of a name sent more than once.
    private static readonly string?[] Texts =
    [
        null, "", " ", "a", "ab", "abc", "abcde", "1", "0", "5", "9", "10", "-1", "-0", "1.5", "1.1", " 7", "7 ",
        "\t7", "+7", "007", "1,5", "1e3", "9000000000", "9007199254740993", "9007199254740994", "NaN", "Infinity",
        "-Infinity", "1e40", "1e400", "true", "TRUE", "yes", Id, " " + Id, "{" + Id + "}", "2026-01-02",
        "2026-01-02T03:04:05Z", "2026-01-02T03:04:05+02:00", "2026-01-02T03:04:05", "10:30", "5/6", "Open", "a&b",
        "1&2", "1&", "&", "&1", "abc&abc", "x&abcd", Id + "&" + Id,
    ];

    private static ArgumentSource Source => new(
        token => Cs.Id("route").Member("Text").Call(Cs.Literal(token)),
        _ => EndpointEmit.GlobalTypeReference("System.Guid").Member("Parse").Call(Cs.Literal(Id)),
        Cs.Id("query"), Cs.Id("caller"), Cs.Id("held"),
        text => [Cs.Return(Cs.Literal(text))]);

    private static string Method(ApiGenerator.Action action)
    {
        var source = Source;
        var statements = new List<CsStatement>();
        if (action.Params.Any(p => p.Kind == "current" && p.TypeFull == "System.Guid"))
            statements.Add(CurrentUserEmit.Refusal(source));
        var arguments = new List<CsExpression>();
        foreach (var parameter in action.Params)
        {
            var bound = ArgumentBinding.Of(parameter, null, source);
            statements.AddRange(bound.Statements);
            arguments.Add(bound.Argument);
        }

        var controller = new CsExpression(ExpressionKind.New, "", Values<CsExpression>.Empty)
        {
            Type = EndpointEmit.GlobalType("Fx.Args"),
        };
        statements.Add(Cs.Return(controller.Member(action.Name).Call(arguments.ToArray()).Await()));

        var method = Cs.Document().Class("Built_" + action.Name).Public().Static()
            .Method(Cs.Generic("global::System.Threading.Tasks.Task", Cs.Type("object")), "Run")
            .Public().Static().Async()
            .Parameter(Cs.Type("global::Fx.Sent"), "route")
            .Parameter(Cs.Type("global::Fx.Sent"), "query")
            .Parameter(Cs.Type("string"), "caller")
            .Parameter(Cs.Type("global::Fx.Token"), "held");
        return method.Body(statements.ToArray()).End().End().Render();
    }

    private static async Task<string> Answered(IResult result)
    {
        var captured = await EndpointRuntimeHarness.CaptureAsync(
            result, EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider());
        return captured.StatusCode + " " + captured.Text;
    }

    [Fact]
    public async Task Every_shape_answers_as_rest_does()
    {
        // A row the generator refuses is left out, and named in the verdict line.
        var probe = EndpointRuntimeHarness.Build("QaParityProbe", QaMatrix.Fixture());
        var left = probe.GeneratorDiagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .SelectMany(d => System.Text.RegularExpressions.Regex.Matches(d.GetMessage(), @"'(A\d+)'")
                .Select(m => m.Groups[1].Value))
            .ToHashSet();
        foreach (var d in probe.GeneratorDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(10))
            Console.WriteLine("QA-PARITY left out: " + d.Id + " " + d.GetMessage());
        var fixture = QaMatrix.Fixture(left: left);
        var declared = CSharpCompilation.Create(
            "QaParity", [CSharpSyntaxTree.ParseText(fixture)], GeneratorCompileHarness.PlatformReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var controller = ApiGenerator.ReadController(declared.GetTypeByMetadataName("Fx.Args")!);

        var emitted = declared.WithAssemblyName("QaParityBuilt")
            .AddSyntaxTrees(controller.Actions.Select(a => CSharpSyntaxTree.ParseText(Method(a))));
        using var stream = new MemoryStream();
        var emit = emitted.Emit(stream);
        Assert.True(emit.Success, string.Join(" | ", emit.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error).Take(20).Select(d => d.ToString())));
        var built = Assembly.Load(stream.ToArray());

        var endpoints = EndpointRuntimeHarness.Endpoints(
            EndpointRuntimeHarness.Build("QaParityServed", fixture).Load(),
            EndpointRuntimeHarness.BaseServices(Id).BuildServiceProvider());

        var differences = new List<string>();
        var compared = 0;
        var accepted = new HashSet<string>();
        var refused = new HashSet<string>();
        var sentType = built.GetType("Fx.Sent")!;

        foreach (var action in controller.Actions)
        {
            var endpoint = endpoints.Single(e => e.RoutePattern.RawText == action.Route);
            var run = built.GetType("Built_" + action.Name)!.GetMethod("Run")!;
            var routed = action.Params.Where(p => p.Kind == "route").Select(p => p.Name).ToList();
            var queried = action.Params.Where(p => p.Kind == "query").Select(p => p.Name).ToList();
            var callers = action.Params.Any(p => p.Kind == "current") ? new[] { Id, "bob", " " + Id, "" } : [Id];

            foreach (var caller in callers)
                foreach (var text in Texts)
                    foreach (var upper in new[] { false, true })
                    {
                        if (upper && (queried.Count == 0 || text is null)) continue;
                        var values = text?.Split('&');
                        var route = Activator.CreateInstance(sentType)!;
                        var query = Activator.CreateInstance(sentType)!;
                        var restRoute = new Dictionary<string, string>();
                        var restQuery = new List<KeyValuePair<string, string?>>();
                        if (values is not null)
                        {
                            foreach (var name in routed)
                            {
                                sentType.GetMethod("Add")!.Invoke(route, [name, new[] { values[0] }]);
                                restRoute[name] = values[0];
                            }

                            foreach (var name in queried)
                            {
                                var sentName = upper ? name.ToUpperInvariant() : name;
                                sentType.GetMethod("Add")!.Invoke(query, [sentName, values]);
                                restQuery.AddRange(values.Select(v => new KeyValuePair<string, string?>(sentName, v)));
                            }
                        }

                        string rest;
                        try
                        {
                            var captured = await EndpointRuntimeHarness.InvokeAsync(
                                endpoint, EndpointRuntimeHarness.BaseServices(caller).BuildServiceProvider(),
                                restRoute, ctx => ctx.Request.QueryString = QueryString.Create(restQuery));
                            var body = captured.Text;
                            if (captured.StatusCode == 400)
                            {
                                using var refusal = JsonDocument.Parse(captured.Body);
                                body = refusal.RootElement.GetProperty("error").GetString()!;
                            }

                            rest = captured.StatusCode + " " + body;
                        }
                        catch (Exception e)
                        {
                            rest = "threw " + e.GetType().Name;
                        }

                        string other;
                        try
                        {
                            var answer = await (Task<object>)run.Invoke(null, [route, query, caller, null])!;
                            other = answer is IResult result ? await Answered(result) : "400 " + (string)answer;
                        }
                        catch (Exception e)
                        {
                            other = "threw " + (e is TargetInvocationException t ? t.InnerException! : e).GetType().Name;
                        }

                        compared++;
                        if (rest.StartsWith("200 ", StringComparison.Ordinal)) accepted.Add(action.Name);
                        if (rest.StartsWith("400 ", StringComparison.Ordinal)) refused.Add(action.Name);
                        if (rest != other)
                            differences.Add(
                                $"{action.Name} {action.Route} text=[{text ?? "<none>"}] upper={upper} "
                                + $"caller=[{caller}] rest=[{rest}] source=[{other}]");
                    }
        }

        var never = controller.Actions.Select(a => a.Name).Where(n => !accepted.Contains(n)).ToList();
        told.WriteLine(
            $"QA-PARITY actions={controller.Actions.Count()} compared={compared} accepting={accepted.Count} "
            + $"refusing={refused.Count} differences={differences.Count} never-accepted=[{string.Join(",", never)}]");
        Console.WriteLine("QA-PARITY refused-by-generator rows: " + string.Join(" ", QaMatrix.Rows
            .Where(r => left.Contains(r.Name)).Select(r => r.Name + ":" + r.Kind + ":" + r.Type + ":" + r.Rule + ";")));
        Console.WriteLine(
            $"QA-PARITY actions={controller.Actions.Count()} compared={compared} accepting={accepted.Count} "
            + $"refusing={refused.Count} differences={differences.Count} never-accepted=[{string.Join(",", never)}]");
        var shown = new StringBuilder();
        foreach (var difference in differences.Take(40)) shown.AppendLine(difference);
        Assert.True(differences.Count == 0, shown.ToString());
    }
}
