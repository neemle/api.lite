using System.Collections.Generic;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class BodyEmit
{
    internal static IEnumerable<CsStatement> Statements(BodyBinding body)
    {
        var value = Cs.Id(body.Name);
        yield return Cs.Local(EndpointEmit.GlobalType(body.TypeFull), body.Name);
        yield return EndpointEmit.Refuse(
            Cs.Unary(CsOperator.Not, EndpointEmit.Global("Microsoft.AspNetCore.Http.HttpRequestJsonExtensions")
                .Member("HasJsonContentType").Call(EndpointEmit.Ctx.Member("Request"))),
            NotJson());
        var charset = body.JsonContext is null ? "HasReadableCharset" : "HasKnownCharset";
        yield return EndpointEmit.Refuse(
            Cs.Unary(CsOperator.Not, ContextBody(charset).Call(EndpointEmit.Ctx.Member("Request"))), NotJson());
        foreach (var statement in Find(body)) yield return statement;
        foreach (var statement in Read(body, value)) yield return statement;
        if (body.Shape is not null)
            yield return EndpointEmit.Refuse(
                Cs.Unary(CsOperator.Not, CsEmit.IsNull(Cs.Id(Missing))), EndpointEmit.Text(Cs.Id(Missing), 400));
        foreach (var statement in Maps(body, value)) yield return statement;
        if (body.Validate)
            foreach (var statement in Validation(body, value)) yield return statement;
    }

    // The member the body leaves out or sends as null is looked for before the body is read, and answered after the
    // rules of the type: a rule that refuses says why in its own words.
    private static IEnumerable<CsStatement> Find(BodyBinding body)
    {
        if (body.Shape is null) yield break;
        CsExpression[] matching = body.JsonContext is null
            ? [Cs.Literal(false)]
            : [Option(body, "PropertyNameCaseInsensitive"), Option(body, "MaxDepth"),
                Option(body, "PropertyNamingPolicy")];
        yield return Cs.Var(Missing, EndpointEmit.Global("Neemle.ApiLite.RequiredBody").Member("FindAsync")
            .Call([EndpointEmit.Ctx.Member("Request"), Cs.Literal(body.Shape), .. matching]).Await());
    }

    private const string Missing = "__missing";

    private static CsExpression Option(BodyBinding body, string name) => TypeInfo(body).Member("Options").Member(name);

    private const string ContextReadFailure = "catch (global::System.Exception __failure) when (__failure is not "
        + "global::System.OperationCanceledException and not global::System.IO.IOException)";

    private static CsExpression Instance(BodyBinding body, CsExpression value) =>
        body.Underlying ? value.Member("Value") : value;

    private static CsExpression TypeInfo(BodyBinding body) =>
        EndpointEmit.Global(body.JsonContext!).Member("Default").Member(body.BodyTypeName);

    private static CsExpression NotJson() =>
        EndpointEmit.Text(EndpointEmit.Error("request body must be JSON"), 400);

    private static CsExpression ContextBody(string member) =>
        EndpointEmit.Global("Neemle.ApiLite.ContextJsonBody").Member(member);

    private static CsBody InvalidJson(BodyBinding body)
    {
        var invalid = Cs.Literal(EndpointEmit.Error("invalid JSON body"));
        var answer = body.Shape is null ? invalid : Cs.Binary(CsOperator.Coalesce, Cs.Id(Missing), invalid);
        return Cs.Body(EndpointEmit.Respond(EndpointEmit.Text(answer, 400)));
    }

    private static IEnumerable<CsStatement> Read(BodyBinding body, CsExpression value)
    {
        var request = EndpointEmit.Ctx.Member("Request");
        var read = body.JsonContext is null
            ? (EndpointEmit.Global(EndpointEmit.JsonLiteHttp).Member("ReadBodyAsync")
                with { TypeArguments = new Values<CsType>(new[] { EndpointEmit.GlobalType(body.TypeFull) }) })
                .Call(request).Await()
            : request.Member("ReadFromJsonAsync").Call(TypeInfo(body)).Await();
        var invalid = Cs.Catch(EndpointEmit.GlobalType("System.Text.Json.JsonException"), InvalidJson(body));
        var assign = EndpointEmit.Assign(value, EndpointEmit.NotNull(read));
        var attempt = body.JsonContext is null
            ? Cs.Body(assign)
            : Cs.Body(Cs.Statement(ContextBody("CheckAsync").Call(request, TypeInfo(body)).Await()), assign);
        var catches = body.JsonContext is null
            ? new[] { invalid }
            : new[] { invalid, EndpointEmit.Catch(ContextReadFailure, InvalidJson(body)) };
        yield return Cs.Try(attempt, new Values<CsCatch>(catches));
        if (!body.ValueType)
            yield return EndpointEmit.Refuse(
                CsEmit.IsNull(value), EndpointEmit.Text(EndpointEmit.Error("request body required"), 400));
    }

    private static IEnumerable<CsStatement> Maps(BodyBinding body, CsExpression value)
    {
        var index = 0;
        foreach (var map in body.Maps ?? [])
        {
            var refusal = "__mapRefusal" + index++;
            var check = EndpointEmit.Global(body.ArgumentValidation).Member("ConfiguredMapBody").Call(
                Cs.Literal(map.Name), Instance(body, value).Member(map.Member), Cs.Literal(map.ArrayValues),
                Cs.Literal(map.ObjectValues));
            yield return EndpointEmit.Refuse(
                EndpointEmit.Is(check, EndpointEmit.Bound(refusal)), EndpointEmit.Text(Cs.Id(refusal), 400));
        }
    }

    private static IEnumerable<CsStatement> Validation(BodyBinding body, CsExpression value)
    {
        var error = Cs.Id("__verr");
        var message = EndpointEmit.Global("Neemle.ApiLite.ValidationResponse").Member("ErrorBody").Call(error);
        var checkedValue = Instance(body, value);
        yield return EndpointEmit.PragmaWarning(DirectiveAction.Disable, "CS0436");
        yield return Cs.Block(
            Cs.Var("__verr", EndpointEmit.Global("Neemle.ApiLite.Validation.GeneratedValidation")
                .Member(body.Validator).Call(checkedValue)),
            EndpointEmit.Refuse(
                EndpointEmit.Is(error, Cs.NotPattern(Cs.ConstantPattern(Cs.Literal(null)))),
                EndpointEmit.Text(message, 400)));
        yield return EndpointEmit.PragmaWarning(DirectiveAction.Restore, "CS0436");
    }
}
