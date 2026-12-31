using System.Collections.Generic;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

// The one builder of what reads a JSON body parameter, over a source: the codec's read, the configured-map checks,
// the validator or collector with its [Check], and the required-member finding.
internal static class BodyEmit
{
    private const string Missing = "__missing";

    private const string NotJson = "request body must be JSON";

    private const string Invalid = "invalid JSON body";

    // REST's own: the request is read, and every refusal is answered 400.
    internal static BodyBinding.Source Rest { get; } = new(
        EndpointEmit.Ctx.Member("Request"), Request: true,
        new BodyBinding.Sink(
            EndpointEmit.Rest.Refuse,
            message => Answered(Response("ErrorBody").Call(message)),
            Answered,
            sink => Answered(Response("ErrorsBody").Call(sink))));

    internal static IEnumerable<CsStatement> Statements(BodyBinding body) => Statements(body, Rest);

    internal static IEnumerable<CsStatement> Statements(BodyBinding body, BodyBinding.Source source)
    {
        var value = Cs.Id(body.Name);
        yield return Cs.Local(EndpointEmit.GlobalType(body.TypeFull), body.Name);
        foreach (var statement in Admission(body, source)) yield return statement;
        foreach (var statement in Find(body, source)) yield return statement;
        foreach (var statement in Read(body, value, source)) yield return statement;
        foreach (var statement in Maps(body, value, source.Refuse)) yield return statement;
        foreach (var statement in Rules(body, value, source.Refuse)) yield return statement;
        // In list mode the validator's answer already holds what is missing.
        if (body.Shape is not null && !(body.Validate && body.ListErrors)) yield return Missed(body, source);
    }

    private static CsStatement[] Answered(CsExpression body) => EndpointEmit.Respond(EndpointEmit.Text(body, 400));

    private static CsStatement When(CsExpression condition, CsStatement[] refusal) =>
        Cs.If(condition, Cs.Body(refusal));

    // A request is judged by its content type and charset before its body is read; bytes have neither.
    private static IEnumerable<CsStatement> Admission(BodyBinding body, BodyBinding.Source source)
    {
        if (!source.Request) yield break;
        var json = EndpointEmit.Global("Microsoft.AspNetCore.Http.HttpRequestJsonExtensions")
            .Member("HasJsonContentType").Call(source.Sent);
        yield return When(Cs.Unary(CsOperator.Not, json), source.Refuse.Text(NotJson));
        var charset = body.JsonContext is null ? "HasReadableCharset" : "HasKnownCharset";
        yield return When(
            Cs.Unary(CsOperator.Not, ContextBody(charset).Call(source.Sent)), source.Refuse.Text(NotJson));
    }

    private static CsStatement Missed(BodyBinding body, BodyBinding.Source source)
    {
        if (!source.Request) return Found(body, source.Refuse);
        if (!body.ListErrors) return When(Present(), source.Refuse.Answer(Cs.Id(Missing)));
        const string listed = "__listed";
        return When(
            EndpointEmit.Is(Required("ListBody").Call(Cs.Id(Missing)), EndpointEmit.Bound(listed)),
            source.Refuse.Answer(Cs.Id(listed)));
    }

    private static CsExpression Present() => Cs.Unary(CsOperator.Not, CsEmit.IsNull(Cs.Id(Missing)));

    // Over bytes the finding is texts, not an answer: the first as a message, in list mode all of them as entries.
    private static CsStatement Found(BodyBinding body, BodyBinding.Sink refuse) =>
        body.ListErrors ? Listed(refuse) : When(Present(), refuse.Message(Cs.Id(Missing)));

    // List mode over bytes: every missing member is an entry of a sink, as ListBody writes them into REST's answer.
    private static CsStatement Listed(BodyBinding.Sink refuse)
    {
        var sink = Cs.Id("__msink");
        CsStatement[] entries =
        [
            Cs.Var("__msink", NewSink()),
            Cs.Statement(Required("AddTo").Call(sink, Cs.Id(Missing))),
            .. refuse.Entries(sink),
        ];
        return When(Cs.Binary(CsOperator.GreaterThan, Cs.Id(Missing).Member("Count"), Cs.Literal(0)), entries);
    }

    private static CsExpression Required(string member) =>
        EndpointEmit.Global("Neemle.ApiLite.RequiredBody").Member(member);

    private static string Finder(bool list, bool request)
    {
        if (list) return request ? "FindAllAsync" : "FindAll";
        return request ? "FindAsync" : "FindMessage";
    }

    // The member the body leaves out or sends as null is looked for before the body is read, and answered after the
    // rules of the type: a rule that refuses says why in its own words.
    private static IEnumerable<CsStatement> Find(BodyBinding body, BodyBinding.Source source)
    {
        if (body.Shape is null) yield break;
        CsExpression[] matching = body.JsonContext is null
            ? [Cs.Literal(false)]
            : [Option(body, "PropertyNameCaseInsensitive"), Option(body, "MaxDepth"),
                Option(body, "PropertyNamingPolicy")];
        var found = Required(Finder(body.ListErrors, source.Request))
            .Call([source.Sent, Cs.Literal(body.Shape), .. matching]);
        yield return Cs.Var(Missing, source.Request ? found.Await() : found);
    }

    private static CsExpression Option(BodyBinding body, string name) => TypeInfo(body).Member("Options").Member(name);

    private const string ContextReadFailure = "catch (global::System.Exception __failure) when (__failure is not "
        + "global::System.OperationCanceledException and not global::System.IO.IOException)";

    private static CsExpression Instance(BodyBinding body, CsExpression value) =>
        body.Underlying ? value.Member("Value") : value;

    private static CsExpression TypeInfo(BodyBinding body) =>
        EndpointEmit.Global(body.JsonContext!).Member("Default").Member(body.BodyTypeName);

    private static CsExpression ContextBody(string member) =>
        EndpointEmit.Global("Neemle.ApiLite.ContextJsonBody").Member(member);

    // What a body the codec refuses is answered with: a member left out or sent as null comes before the codec.
    private static CsBody InvalidJson(BodyBinding body, BodyBinding.Source source)
    {
        if (body.Shape is null) return Cs.Body(source.Refuse.Text(Invalid));
        if (!source.Request)
        {
            CsStatement[] refused = [Found(body, source.Refuse), .. source.Refuse.Text(Invalid)];
            return Cs.Body(refused);
        }
        var missing = body.ListErrors ? Required("ListBody").Call(Cs.Id(Missing)) : Cs.Id(Missing);
        var invalid = Cs.Literal(EndpointEmit.Error(Invalid));
        return Cs.Body(source.Refuse.Answer(Cs.Binary(CsOperator.Coalesce, missing, invalid)));
    }

    private static IEnumerable<CsStatement> Read(BodyBinding body, CsExpression value, BodyBinding.Source source)
    {
        var invalid = Cs.Catch(
            EndpointEmit.GlobalType("System.Text.Json.JsonException"), InvalidJson(body, source));
        var catches = body.JsonContext is null
            ? new[] { invalid }
            : new[] { invalid, EndpointEmit.Catch(ContextReadFailure, InvalidJson(body, source)) };
        var attempt = source.Request
            ? Awaited(body, value, source.Sent)
            : Cs.Body(EndpointEmit.Assign(value, EndpointEmit.NotNull(Decoded(body, source.Sent))));
        yield return Cs.Try(attempt, new Values<CsCatch>(catches));
        if (!body.ValueType)
            yield return When(CsEmit.IsNull(value), source.Refuse.Text("request body required"));
    }

    private static CsExpression Codec() => EndpointEmit.Global(EndpointEmit.JsonLiteHttp);

    private static CsExpression Typed(CsExpression reader, BodyBinding body) =>
        reader with { TypeArguments = new Values<CsType>(new[] { EndpointEmit.GlobalType(body.TypeFull) }) };

    // A request: the context path checks it first, and both paths await.
    private static CsBody Awaited(BodyBinding body, CsExpression value, CsExpression request)
    {
        var read = body.JsonContext is null
            ? Typed(Codec().Member("ReadBodyAsync"), body).Call(request).Await()
            : request.Member("ReadFromJsonAsync").Call(TypeInfo(body)).Await();
        var assign = EndpointEmit.Assign(value, EndpointEmit.NotNull(read));
        return body.JsonContext is null
            ? Cs.Body(assign)
            : Cs.Body(Cs.Statement(ContextBody("CheckAsync").Call(request, TypeInfo(body)).Await()), assign);
    }

    // Bytes: one call, which on the context path checks and reads.
    private static CsExpression Decoded(BodyBinding body, CsExpression bytes) =>
        body.JsonContext is null
            ? Typed(Codec().Member("ReadBody"), body).Call(bytes)
            : ContextBody("Read").Call(bytes, TypeInfo(body));

    private static IEnumerable<CsStatement> Maps(BodyBinding body, CsExpression value, BodyBinding.Sink refuse)
    {
        var index = 0;
        foreach (var map in body.Maps ?? [])
        {
            var refusal = "__mapRefusal" + index++;
            var check = EndpointEmit.Global(body.ArgumentValidation).Member("ConfiguredMapBody").Call(
                Cs.Literal(map.Name), Instance(body, value).Member(map.Member), Cs.Literal(map.ArrayValues),
                Cs.Literal(map.ObjectValues));
            yield return When(
                EndpointEmit.Is(check, EndpointEmit.Bound(refusal)), refuse.Answer(Cs.Id(refusal)));
        }
    }

    private static IEnumerable<CsStatement> Rules(BodyBinding body, CsExpression value, BodyBinding.Sink refuse)
    {
        if (!body.Validate) yield break;
        yield return EndpointEmit.PragmaWarning(DirectiveAction.Disable, "CS0436");
        yield return body.ListErrors ? Collected(body, value, refuse) : Validation(body, value, refuse);
        yield return EndpointEmit.PragmaWarning(DirectiveAction.Restore, "CS0436");
    }

    private static CsExpression GeneratedValidator(string method) =>
        EndpointEmit.Global("Neemle.ApiLite.Validation.GeneratedValidation").Member(method);

    private static CsExpression Response(string member) =>
        EndpointEmit.Global("Neemle.ApiLite.ValidationResponse").Member(member);

    private static CsStatement Validation(BodyBinding body, CsExpression value, BodyBinding.Sink refuse)
    {
        var error = Cs.Id("__verr");
        return Cs.Block(
            Cs.Var("__verr", GeneratedValidator(body.Validator).Call(Instance(body, value))),
            When(
                EndpointEmit.Is(error, Cs.NotPattern(Cs.ConstantPattern(Cs.Literal(null)))), refuse.Message(error)));
    }

    private static CsExpression NewSink() => new CsExpression(ExpressionKind.New, "", Values<CsExpression>.Empty)
    {
        Type = EndpointEmit.GlobalType("Neemle.ApiLite.ValidationErrorSink"),
    };

    // List mode (APIL-127): every broken rule, up to the sink's cap. Collect stands in the place of Validate, so a
    // [Check] still runs once.
    private static CsStatement Collected(BodyBinding body, CsExpression value, BodyBinding.Sink refuse)
    {
        var sink = Cs.Id("__vsink");
        var collect = "Collect" + body.Validator.Substring("Validate".Length);
        var statements = new List<CsStatement>
        {
            Cs.Var("__vsink", NewSink()),
            Cs.Statement(GeneratedValidator(collect).Call(Instance(body, value), sink)),
        };
        if (body.Shape is not null) statements.Add(Cs.Statement(Required("AddTo").Call(sink, Cs.Id(Missing))));
        statements.Add(When(
            Cs.Binary(CsOperator.GreaterThan, sink.Member("Count"), Cs.Literal(0)), refuse.Entries(sink)));
        return Cs.Block(statements.ToArray());
    }
}
