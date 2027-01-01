using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Neemle.ApiLite.Generator;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-271 QA (throwaway) AC3: the builder over bytes against REST over a request holding the same bytes.
public sealed class QaBytesDiff
{
    private static BodyBinding.Source OverBytes => new(
        Cs.Id("sent"), Request: false,
        new BodyBinding.Sink(
            text => [Cs.Return(Cs.Literal("error:" + text))],
            message => [Cs.Return(Cs.Binary(CsOperator.Add, Cs.Literal("error:"), message))],
            answer => [Cs.Return(Cs.Binary(CsOperator.Add, Cs.Literal("answer:"), answer))],
            sink => [Cs.Return(sink)]));

    private static IEnumerable<string> Method(
        ApiGenerator.Controller controller, string? json, ApiLiteBindings bindings)
    {
        var action = controller.Actions.Single();
        var body = action.Params.Single();
        var statements = ApiGenerator.BodyStatements(body, json, bindings, OverBytes).ToList();
        var made = new CsExpression(ExpressionKind.New, "", Values<CsExpression>.Empty)
        {
            Type = EndpointEmit.GlobalType("Fx.Bodies"),
        };
        statements.Add(Cs.Return(made.Member(action.Name).Call(Cs.Id(body.Name)).Await()));
        yield return Cs.Document().Class("BuiltBytes").Public().Static()
            .Method(Cs.Generic("global::System.Threading.Tasks.Task", Cs.Type("object")), "Run")
            .Public().Static().Async()
            .Parameter(EndpointEmit.GlobalType("byte[]"), "sent")
            .Body(statements.ToArray()).End().End().Render();
    }

    private static async Task<string> Run(QaBodies.Built built, byte[] body)
    {
        var run = built.Assembly.GetType("BuiltBytes")!.GetMethod("Run")!;
        try
        {
            var answer = await (Task<object>)run.Invoke(null, [body.ToArray()])!;
            if (answer is ValidationErrorSink sink) return QaBodies.Entries(sink.Errors, sink.Truncated);
            if (answer is string text)
                return text.StartsWith("answer:", StringComparison.Ordinal)
                    ? QaBodies.Refused(text["answer:".Length..])
                    : QaBodies.Stable(text);
            var captured = await EndpointRuntimeHarness.CaptureAsync((IResult)answer, built.Services);
            return "ok:" + QaBodies.Stable(captured.Text);
        }
        catch (Exception failure)
        {
            var inner = failure is System.Reflection.TargetInvocationException t ? t.InnerException! : failure;
            return "threw:" + inner.GetType().Name;
        }
    }

    [Fact]
    public async Task Bytes_answer_as_a_request()
    {
        var into = Path.Combine(LibraryTree.Root, ".dev-temp", "qa");
        Directory.CreateDirectory(into);
        var summary = new StringBuilder();
        var differences = new List<string>();
        var rows = 0;
        foreach (var shape in QaBodies.Shapes)
        foreach (var stj in new[] { false, true })
        foreach (var list in new[] { false, true })
        {
            var tag = shape.Name + "|" + (stj ? "stj" : "lite") + "|" + (list ? "list" : "first");
            QaBodies.Built built;
            try
            {
                built = QaBodies.Build(shape, list, stj, Method);
            }
            catch (Exception failure)
            {
                summary.AppendLine(tag + " UNBUILT " + QaBodies.Stable(failure.Message.ReplaceLineEndings(" ")));
                continue;
            }

            var corpus = QaBodies.Corpus(shape);
            var found = 0;
            for (var i = 0; i < corpus.Count; i++)
            {
                var rest = await QaBodies.OverRest(built, corpus[i], "application/json");
                var bytes = await Run(built, corpus[i]);
                rows++;
                if (rest == bytes) continue;
                found++;
                if (found <= 6)
                    differences.Add(tag + " #" + i + " body=" + Convert.ToBase64String(corpus[i].Take(300).ToArray())
                        + " text=" + Encoding.UTF8.GetString(corpus[i].Take(160).ToArray())
                        + "\n   rest =" + Cut(rest) + "\n   bytes=" + Cut(bytes));
            }

            summary.AppendLine(tag + " inputs=" + corpus.Count + " different=" + found);
        }

        File.WriteAllText(Path.Combine(into, "bytes-summary.txt"), summary.ToString());
        File.WriteAllText(Path.Combine(into, "bytes-differences.txt"), string.Join("\n", differences));
        Assert.True(differences.Count == 0, rows + " rows; " + string.Join("\n", differences.Take(40)));
    }

    private static string Cut(string text) => text.Length > 500 ? text[..500] + "..." : text;
}
