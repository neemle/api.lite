using System.Collections.Concurrent;
using System.Reflection;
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

namespace Neemle.ApiLite.Tests;

// APIL-270: the route, query, [CurrentUser] and [CurrentPat] steps REST emits, built by the same builder over values
// that are not from a request. Each row is run twice: through the generated REST endpoint and through a method made of
// the builder's statements, whose values are plain strings and whose refusal sink returns the text. The two must give
// the same answer, and the row states it, so that the two cannot agree on a wrong one.
[Trait("Layer", "Unit")]
public sealed class RestArgumentSourceTests
{
    // Sent is what a caller sent, held outside any request. It answers as the query of a request answers: by name
    // without case, no text for an absent name.
    private const string Fixture = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Globalization;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Microsoft.Extensions.Primitives;
        using Neemle.ApiLite;

        namespace Fx;

        public sealed class Token
        {
            public string Name { get; set; } = "";
            public override string ToString() => Name;
        }

        public sealed class Sent
        {
            private readonly Dictionary<string, StringValues> values = new(StringComparer.OrdinalIgnoreCase);
            public void Add(string name, string[] texts) => values[name] = texts;
            public StringValues this[string name] => values.TryGetValue(name, out var held) ? held : StringValues.Empty;
            public bool TryGetValue(string name, out StringValues held) => values.TryGetValue(name, out held);
            public string Text(string name) => this[name].ToString();
        }

        public static class Show
        {
            public static Task<IResult> As(object? value) => Task.FromResult(Results.Text(Say(value), "text/plain"));

            private static string Say(object? value) => value switch
            {
                null => "null",
                DateTime at => at.Ticks + "/" + at.Kind,
                DateOnly day => day.DayNumber.ToString(CultureInfo.InvariantCulture),
                IReadOnlyList<string> many => "[" + string.Join("|", many) + "]",
                IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString()!,
            };
        }

        [ApiController]
        public sealed class Args
        {
            [Get("route/string/{v}")] public Task<IResult> RouteString(string v) => Show.As(v);
            [Get("route/guid/{v}")] public Task<IResult> RouteGuid(Guid v) => Show.As(v);
            [Get("route/bool/{v}")] public Task<IResult> RouteBool(bool v) => Show.As(v);
            [Get("route/int/{v}")] public Task<IResult> RouteInt(int v) => Show.As(v);
            [Get("route/long/{v}")] public Task<IResult> RouteLong(long v) => Show.As(v);
            [Get("route/double/{v}")] public Task<IResult> RouteDouble(double v) => Show.As(v);
            [Get("route/float/{v}")] public Task<IResult> RouteFloat(float v) => Show.As(v);
            [Get("route/decimal/{v}")] public Task<IResult> RouteDecimal(decimal v) => Show.As(v);
            [Get("route/datetime/{v}")] public Task<IResult> RouteDateTime(DateTime v) => Show.As(v);
            [Get("route/dateonly/{v}")] public Task<IResult> RouteDateOnly(DateOnly v) => Show.As(v);
            [Get("route/maybe/{v}")] public Task<IResult> RouteMaybe(int? v) => Show.As(v);

            [Get("need/string")] public Task<IResult> NeedString(string v) => Show.As(v);
            [Get("need/guid")] public Task<IResult> NeedGuid(Guid v) => Show.As(v);
            [Get("need/bool")] public Task<IResult> NeedBool(bool v) => Show.As(v);
            [Get("need/int")] public Task<IResult> NeedInt(int v) => Show.As(v);
            [Get("need/long")] public Task<IResult> NeedLong(long v) => Show.As(v);
            [Get("need/double")] public Task<IResult> NeedDouble(double v) => Show.As(v);
            [Get("need/float")] public Task<IResult> NeedFloat(float v) => Show.As(v);
            [Get("need/decimal")] public Task<IResult> NeedDecimal(decimal v) => Show.As(v);
            [Get("need/datetime")] public Task<IResult> NeedDateTime(DateTime v) => Show.As(v);
            [Get("need/dateonly")] public Task<IResult> NeedDateOnly(DateOnly v) => Show.As(v);
            [Get("may/string")] public Task<IResult> MayString(string? v) => Show.As(v);
            [Get("may/int")] public Task<IResult> MayInt(int? v) => Show.As(v);
            [Get("may/double")] public Task<IResult> MayDouble(double? v) => Show.As(v);
            [Get("many")] public Task<IResult> Many(IReadOnlyList<string> v) => Show.As(v);

            [Get("rule/route/{v}")]
            public Task<IResult> RuleRoute([ApiParam("v", MinLength = 2, MaxLength = 4)] string v) => Show.As(v);
            [Get("rule/format")]
            public Task<IResult> RuleFormat([ApiParam("v", Format = "uuid")] string v) => Show.As(v);
            [Get("rule/set")]
            public Task<IResult> RuleSet([ApiParam("v", Values = new[] { "a", "b" })] string? v) => Show.As(v);
            [Get("rule/range")]
            public Task<IResult> RuleRange([ApiParam("v", Minimum = 1, Maximum = 9)] int v) => Show.As(v);
            [Get("rule/many")]
            public Task<IResult> RuleMany([ApiParam("v", Single = true, MaxLength = 3)] IReadOnlyList<string> v) =>
                Show.As(v);

            [Get("user/guid")] public Task<IResult> UserGuid([CurrentUser] Guid user) => Show.As(user);
            [Get("user/text")] public Task<IResult> UserText([CurrentUser] string user) => Show.As(user);
            [Get("pat")] public Task<IResult> Pat([CurrentPat] Token? token) => Show.As(token);
        }
        """;

    private const string Id = "11111111-1111-1111-1111-111111111111";

    private const string Other = "22222222-2222-2222-2222-222222222222";

    private const string Held = "33333333-3333-3333-3333-333333333333";

    private const string NotGuid = "the current user's identifier is not a GUID";

    // What the builder is given here: none of it reads a request, and a refusal returns its text.
    private static ArgumentSource Source(CsExpression pat) => new(
        token => Cs.Id("route").Member("Text").Call(Cs.Literal(token)),
        _ => EndpointEmit.GlobalTypeReference("System.Guid").Member("Parse").Call(Cs.Literal(Held)),
        Cs.Id("query"), new(Cs.Id("caller"), pat),
        text => [Cs.Return(Cs.Literal(text))]);

    private static ArgumentSource AsRest => Source(EndpointEmit.NotNull(CsEmit.Default()));

    private static readonly Lazy<CSharpCompilation> Declared = new(() => CSharpCompilation.Create(
        "RestArguments", [CSharpSyntaxTree.ParseText(Fixture)], GeneratorCompileHarness.PlatformReferences(),
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)));

    private static readonly Lazy<ApiGenerator.Controller> Read = new(() =>
        ApiGenerator.ReadController(Declared.Value.GetTypeByMetadataName("Fx.Args")!));

    private static readonly Lazy<List<RouteEndpoint>> Rest = new(() => EndpointRuntimeHarness.Endpoints(
        EndpointRuntimeHarness.Build("RestArgumentsServed", Fixture).Load(),
        EndpointRuntimeHarness.BaseServices(Id).BuildServiceProvider()));

    // One assembly for each action: a builder that fails for one parameter kind reds only the rows of that kind.
    private static readonly ConcurrentDictionary<string, Lazy<Assembly>> Built = new(StringComparer.Ordinal);

    private static ApiGenerator.Action ActionOf(string name) => Read.Value.Actions.Single(a => a.Name == name);

    // With a plan, the parameter is one the plan's model gate hooks.
    private static string Method(ApiGenerator.Action action, ArgumentSource source, ModelHookPlan? plan)
    {
        var statements = new List<CsStatement>();
        if (action.Params.Any(p => p.Kind == "current" && p.TypeFull == "System.Guid"))
            statements.Add(CurrentUserEmit.Refusal(source));
        var arguments = new List<CsExpression>();
        foreach (var parameter in action.Params)
        {
            var hooked = plan is null ? parameter : parameter with { ModelToken = plan.Own.Token };
            var bound = ArgumentBinding.Of(hooked, plan, source);
            statements.AddRange(bound.Statements);
            arguments.Add(bound.Argument);
        }

        var controller = new CsExpression(ExpressionKind.New, "", Values<CsExpression>.Empty)
        {
            Type = EndpointEmit.GlobalType("Fx.Args"),
        };
        statements.Add(Cs.Return(controller.Member(action.Name).Call(arguments.ToArray()).Await()));

        return Rendered(
            statements, ("global::Fx.Sent", "route"), ("global::Fx.Sent", "query"), ("string", "caller"),
            ("global::Fx.Token", "held"));
    }

    private static string Rendered(List<CsStatement> statements, params (string Type, string Name)[] parameters)
    {
        var method = Cs.Document().Class("Built").Public().Static()
            .Method(Cs.Generic("global::System.Threading.Tasks.Task", Cs.Type("object")), "Run")
            .Public().Static().Async();
        foreach (var (type, name) in parameters) method = method.Parameter(Cs.Type(type), name);
        return method.Body(statements.ToArray()).End().End().Render();
    }

    private static Assembly Emitted(string name, string method)
    {
        var compilation = Declared.Value
            .WithAssemblyName("Built_" + name + "_" + Guid.NewGuid().ToString("N"))
            .AddSyntaxTrees(CSharpSyntaxTree.ParseText(method));
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.True(emit.Success, string.Join(" | ", emit.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString())));
        return Assembly.Load(stream.ToArray());
    }

    private static Assembly Compile(string name, ArgumentSource source, ModelHookPlan? plan = null) =>
        Emitted(name, Method(ActionOf(name), source, plan));

    // A row's values: none when the name was not sent, and one value for each '&' of the row's text.
    private static string[]? Values(string? sent) => sent?.Split('&');

    private static async Task<(int Status, string Text)> Answered(IResult result)
    {
        var captured = await EndpointRuntimeHarness.CaptureAsync(
            result, EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider());
        return (captured.StatusCode, captured.Text);
    }

    private static async Task<(int Status, string Text)> OverValues(
        Assembly built, string name, string? sent, string caller, string? token = null)
    {
        var sentType = built.GetType("Fx.Sent")!;
        var route = Activator.CreateInstance(sentType)!;
        var query = Activator.CreateInstance(sentType)!;
        if (Values(sent) is { } values)
        {
            var into = ActionOf(name).Params.Any(p => p.Kind == "route") ? route : query;
            sentType.GetMethod("Add")!.Invoke(into, ["v", values]);
        }

        object? held = null;
        if (token is not null)
        {
            var tokenType = built.GetType("Fx.Token")!;
            held = Activator.CreateInstance(tokenType)!;
            tokenType.GetProperty("Name")!.SetValue(held, token);
        }

        var run = built.GetType("Built")!.GetMethod("Run")!;
        var answer = await (Task<object>)run.Invoke(null, [route, query, caller, held])!;
        return answer is IResult accepted ? await Answered(accepted) : (400, (string)answer);
    }

    private static async Task<(int Status, string Text)> OverRest(string name, string? sent, string caller)
    {
        var action = ActionOf(name);
        var endpoint = Rest.Value.Single(e => e.RoutePattern.RawText == action.Route);
        var route = new Dictionary<string, string>();
        var query = new List<KeyValuePair<string, string?>>();
        foreach (var value in Values(sent) ?? [])
            if (action.Params.Any(p => p.Kind == "route")) route["v"] = value;
            else query.Add(new("v", value));

        var captured = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, EndpointRuntimeHarness.BaseServices(caller).BuildServiceProvider(), route,
            ctx => ctx.Request.QueryString = QueryString.Create(query));
        if (captured.StatusCode != 400) return (captured.StatusCode, captured.Text);
        using var refusal = JsonDocument.Parse(captured.Body);
        return (400, refusal.RootElement.GetProperty("error").GetString()!);
    }

    private static async Task Same(string name, string? sent, int status, string text, string caller = Id)
    {
        var built = Built.GetOrAdd(name, n => new Lazy<Assembly>(() => Compile(n, AsRest))).Value;

        Assert.Equal((status, text), await OverRest(name, sent, caller));
        Assert.Equal((status, text), await OverValues(built, name, sent, caller));
    }

    private static string Route(string type) => "route parameter 'v' must be a valid " + type;

    private static string Query(string type) => "query parameter 'v' must be a valid " + type;

    private static string Required(string type) => "query parameter 'v' is required and must be a valid " + type;

    private static string Ticks() =>
        new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).Ticks + "/Utc";

    private static string Day() => new DateOnly(2026, 1, 2).DayNumber.ToString();

    [Theory(DisplayName = "[APIL-270] AC3 a route value from a source is accepted as REST accepts it")]
    [InlineData("RouteString", "a b", "a b")]
    [InlineData("RouteGuid", Id, Id)]
    [InlineData("RouteBool", "true", "True")]
    [InlineData("RouteInt", "-5", "-5")]
    [InlineData("RouteLong", "9000000000", "9000000000")]
    [InlineData("RouteDouble", "1.5", "1.5")]
    [InlineData("RouteFloat", "2.5", "2.5")]
    [InlineData("RouteDecimal", "3.25", "3.25")]
    [InlineData("RouteDateOnly", "2026-01-02", null)]
    [InlineData("RouteDateTime", "2026-01-02T03:04:05Z", null)]
    [InlineData("RouteMaybe", "7", "7")]
    [InlineData("RouteMaybe", "", "null")]
    public Task A_route_value_is_accepted_alike(string action, string sent, string? shown) =>
        Same(action, sent, 200, shown ?? (action == "RouteDateOnly" ? Day() : Ticks()));

    [Theory(DisplayName = "[APIL-270] AC3 a route value from a source is refused as REST refuses it, with its text")]
    [InlineData("RouteGuid", "x", "guid")]
    [InlineData("RouteGuid", " " + Id, "guid")]
    [InlineData("RouteBool", "yes", "bool")]
    [InlineData("RouteInt", "x", "int")]
    [InlineData("RouteLong", "1.5", "long")]
    [InlineData("RouteDouble", "NaN", "double")]
    [InlineData("RouteFloat", "Infinity", "float")]
    [InlineData("RouteDecimal", "x", "decimal")]
    [InlineData("RouteDateTime", "10:30", "datetime")]
    [InlineData("RouteDateOnly", "5/6", "dateonly")]
    [InlineData("RouteMaybe", "x", "int")]
    public Task A_route_value_is_refused_alike(string action, string sent, string type) =>
        Same(action, sent, 400, Route(type));

    [Theory(DisplayName = "[APIL-270] AC3 a query value from a source is accepted as REST accepts it")]
    [InlineData("NeedString", "", "")]
    [InlineData("NeedGuid", Id, Id)]
    [InlineData("NeedBool", "false", "False")]
    [InlineData("NeedInt", "7", "7")]
    [InlineData("NeedLong", "9000000000", "9000000000")]
    [InlineData("NeedDouble", "1.5", "1.5")]
    [InlineData("NeedFloat", "2.5", "2.5")]
    [InlineData("NeedDecimal", "3.25", "3.25")]
    [InlineData("NeedDateOnly", "2026-01-02", null)]
    [InlineData("NeedDateTime", "2026-01-02T03:04:05Z", null)]
    [InlineData("MayString", null, "null")]
    [InlineData("MayString", "a", "a")]
    [InlineData("MayInt", null, "null")]
    [InlineData("MayInt", "", "null")]
    [InlineData("MayDouble", "1.5", "1.5")]
    [InlineData("Many", null, "[]")]
    [InlineData("Many", "a&b", "[a|b]")]
    public Task A_query_value_is_accepted_alike(string action, string? sent, string? shown) =>
        Same(action, sent, 200, shown ?? (action == "NeedDateOnly" ? Day() : Ticks()));

    [Theory(DisplayName = "[APIL-270] AC3 a query value from a source is refused as REST refuses it, with its text")]
    [InlineData("NeedGuid", "x", "guid")]
    [InlineData("NeedGuid", null, "guid")]
    [InlineData("NeedBool", "yes", "bool")]
    [InlineData("NeedInt", null, "int")]
    [InlineData("NeedInt", " 7", "int")]
    [InlineData("NeedLong", "x", "long")]
    [InlineData("NeedDouble", "1&2", "double")]
    [InlineData("NeedDouble", "NaN", "double")]
    [InlineData("NeedFloat", "x", "float")]
    [InlineData("NeedDecimal", "x", "decimal")]
    [InlineData("NeedDateTime", "10:30", "datetime")]
    [InlineData("NeedDateOnly", "5/6", "dateonly")]
    public Task A_required_query_value_is_refused_alike(string action, string? sent, string type) =>
        Same(action, sent, 400, Required(type));

    [Theory(DisplayName = "[APIL-270] AC3 an optional query value from a source is refused as REST refuses it")]
    [InlineData("MayInt", "x", "int")]
    [InlineData("MayInt", "7 ", "int")]
    [InlineData("MayDouble", "1&2", "double")]
    [InlineData("MayDouble", "x", "double")]
    public Task An_optional_query_value_is_refused_alike(string action, string sent, string type) =>
        Same(action, sent, 400, Query(type));

    [Fact(DisplayName = "[APIL-270] AC3 a required query text that was not sent is refused alike")]
    public Task A_required_text_that_is_absent_is_refused_alike() =>
        Same("NeedString", null, 400, "query parameter 'v' is required");

    [Theory(DisplayName = "[APIL-270] AC3 a query text sent twice is refused alike")]
    [InlineData("NeedString")]
    [InlineData("MayString")]
    [InlineData("RuleMany")]
    public Task A_text_sent_twice_is_refused_alike(string action) =>
        Same(action, "a&b", 400, ApiParams.Repeated("v"));

    [Theory(DisplayName = "[APIL-270] AC3 an [ApiParam] rule refuses a value from a source as REST does")]
    [InlineData("RuleRoute", "a", "v must be at least 2 characters")]
    [InlineData("RuleRoute", "abcde", "v must be at most 4 characters")]
    [InlineData("RuleFormat", "x", "v must be a UUID")]
    [InlineData("RuleSet", "c", "v must be one of: a, b")]
    [InlineData("RuleRange", "0", "v must be at least 1")]
    [InlineData("RuleRange", "10", "v must be at most 9")]
    [InlineData("RuleMany", "abcd", "v must be at most 3 characters")]
    public Task A_rule_refuses_alike(string action, string sent, string refusal) => Same(action, sent, 400, refusal);

    [Theory(DisplayName = "[APIL-270] AC3 a value its [ApiParam] rules allow is accepted alike")]
    [InlineData("RuleRoute", "abc", "abc")]
    [InlineData("RuleFormat", Id, Id)]
    [InlineData("RuleSet", null, "null")]
    [InlineData("RuleRange", "9", "9")]
    [InlineData("RuleMany", "abc", "[abc]")]
    public Task A_rule_accepts_alike(string action, string? sent, string shown) => Same(action, sent, 200, shown);

    [Theory(DisplayName = "[APIL-270] AC3 [CurrentUser] takes the source's caller as REST takes its own, and a "
        + "Guid parameter refuses one that is no GUID with REST's text")]
    [InlineData("UserGuid", Id, 200, Id)]
    [InlineData("UserGuid", "bob", 400, NotGuid)]
    [InlineData("UserText", "bob", 200, "bob")]
    public Task A_current_user_is_bound_alike(string action, string caller, int status, string text) =>
        Same(action, null, status, text, caller);

    [Fact(DisplayName = "[APIL-270] AC3 [CurrentPat] is null from a source that hands what REST hands")]
    public Task A_current_pat_is_null_as_on_rest() => Same("Pat", null, 200, "null");

    [Fact(DisplayName = "[APIL-270] [CurrentPat] takes what another source hands it")]
    public async Task A_current_pat_is_what_the_source_hands() => Assert.Equal(
        (200, "agent"),
        await OverValues(Compile("Pat", Source(Cs.Id("held"))), "Pat", null, Id, "agent"));

    [Theory(DisplayName = "[APIL-270] AC1 the model id and the denial audit's id a gate reads from the route come from "
        + "the source and are refused through its sink")]
    [InlineData(Id, Other, Id + "," + Other)]
    [InlineData("x", Other, "route parameter 'tenantId' must be a valid guid")]
    [InlineData(Id, "x", "route parameter 'scopeId' must be a valid guid")]
    [InlineData("x", "x", "route parameter 'scopeId' must be a valid guid")]
    public async Task A_gate_id_is_read_from_the_source(string tenant, string scope, string answered)
    {
        // In REST's order: the denial audit's id is read before the model's.
        var statements = RouteBinding.Audit("scopeId", AsRest)
            .Concat(RouteBinding.Id("__tenantId", "tenantId", "System.Guid", AsRest))
            .ToList();
        statements.Add(Cs.Return(EndpointEmit.GlobalTypeReference("System.String").Member("Join")
            .Call(Cs.Literal(","), Cs.Id("__tenantId"), Cs.Id(EndpointEmit.AuditLocal("scopeId")))));
        var built = Emitted("Gate", Rendered(statements, ("global::Fx.Sent", "route")));
        var sent = built.GetType("Fx.Sent")!;
        var route = Activator.CreateInstance(sent)!;
        sent.GetMethod("Add")!.Invoke(route, ["tenantId", new[] { tenant }]);
        sent.GetMethod("Add")!.Invoke(route, ["scopeId", new[] { scope }]);

        var run = built.GetType("Built")!.GetMethod("Run")!;

        Assert.Equal(answered, await (Task<object>)run.Invoke(null, [route])!);
    }

    [Fact(DisplayName = "[APIL-270] AC1 a route token a model gate hooks takes what the source says the gate holds")]
    public async Task A_hooked_route_token_takes_what_the_gate_holds()
    {
        var model = new ModelDeclaration(
            "v", "System.Guid", "Fx.Access", null, new ModelMethods(null, null, null, null));
        var plan = new ModelHookPlan([model], null, null, "Fx.Facts", null);

        var built = Compile("RouteGuid", AsRest, plan);

        Assert.Equal((200, Held), await OverValues(built, "RouteGuid", Other, Id));
    }

    [Fact(DisplayName = "[APIL-270] the builder refuses a parameter of a kind it does not bind")]
    public void A_kind_the_builder_does_not_bind_is_refused()
    {
        var body = ActionOf("RouteString").Params[0] with { Kind = "body" };

        Assert.Throws<ArgumentOutOfRangeException>(() => ArgumentBinding.Of(body, null, AsRest));
    }
}
