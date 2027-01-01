using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

public sealed class Qa240Probe(ITestOutputHelper output)
{
    private const string G = ArgumentCases.Guid;

    private const string Extra = """

        namespace Shop
        {
            [ApiController("qa")]
            public sealed class QaController
            {
                public QaController(OperationScript script) => script.Log.Add("controller");

                [Grpc] [Get("f1a")] public Task<Outcome<int>> F1a(int? page = 5) => Seen.Ran(page);
                [Grpc] [Get("f1b")] public Task<Outcome<int>> F1b(int page = 5) => Seen.Ran(page);
                [Grpc] [Get("f1c")] public Task<Outcome<int>> F1c(string? s = "x") => Seen.Ran(s);
                [Grpc] [Get("f1d/{page:int?}")] public Task<Outcome<int>> F1d(int? page = 5) => Seen.Ran(page);
                [Grpc] [Get("f1e/{page:int=7}")] public Task<Outcome<int>> F1e(int? page = 1) => Seen.Ran(page);
                [Grpc] [Get("dec/{v:decimal}")] public Task<Outcome<int>> Dec(decimal v) => Seen.Ran(v);
                [Grpc] [Get("cap/{v:INT}")] public Task<Outcome<int>> Cap(int v) => Seen.Ran(v);
                [Grpc] [Get("capdec/{v:Decimal}")] public Task<Outcome<int>> CapDec(decimal v) => Seen.Ran(v);
                [Grpc] [Get("capreq/{v:Required}")] public Task<Outcome<int>> CapReq(string v) => Seen.Ran(v);
                [Grpc] [Get("dbl/{v:double}")] public Task<Outcome<int>> Dbl(double v) => Seen.Ran(v);
                [Grpc] [Get("flt/{v:float}")] public Task<Outcome<int>> Flt(float v) => Seen.Ran(v);
                [Grpc] [Get("dt/{v:datetime}")] public Task<Outcome<int>> Dt(DateTime v) => Seen.Ran(v);
                [Grpc] [Get("bl/{v:bool}")] public Task<Outcome<int>> Bl(bool v) => Seen.Ran(v);
                [Grpc] [Get("req/{v:int:required}")] public Task<Outcome<int>> Req(int v) => Seen.Ran(v);
                [Grpc] [Get("catch/{**v}")] public Task<Outcome<int>> Catch(string? v) => Seen.Ran(v);
                [Grpc] [Get("catchreq/{*v:required}")] public Task<Outcome<int>> CatchReq(string v) => Seen.Ran(v);
                [Grpc] [Get("catchint/{**v:int}")] public Task<Outcome<int>> CatchInt(int? v) => Seen.Ran(v);
                [Grpc] [Get("catchplain/{**v}")] public Task<Outcome<int>> CatchPlain(int? v) => Seen.Ran(v);
                [Grpc] [Get("catchdec/{**v:decimal}")] public Task<Outcome<int>> CatchDec(decimal? v) => Seen.Ran(v);
                [Grpc] [Get("catchnn/{**v:int}")] public Task<Outcome<int>> CatchNn(int v) => Seen.Ran(v);
                [Grpc] [Get("catchidef/{**v:int=3}")] public Task<Outcome<int>> CatchIDef(int? v) => Seen.Ran(v);
                [Grpc] [Get("catchdef/{**v=a/b}")] public Task<Outcome<int>> CatchDef(string v) => Seen.Ran(v);
                [Grpc] [Get("opt/{v?}")] public Task<Outcome<int>> Opt(string v) => Seen.Ran(v);
                [Grpc] [Get("optint/{v:int?}")] public Task<Outcome<int>> OptInt(int? v) => Seen.Ran(v);
                [Grpc] [Get("optplain/{v?}")] public Task<Outcome<int>> OptPlain(int? v) => Seen.Ran(v);
                [Grpc] [Get("optdec/{v:decimal?}")] public Task<Outcome<int>> OptDec(decimal? v) => Seen.Ran(v);
                [Grpc] [Get("optreq/{v:required?}")] public Task<Outcome<int>> OptReq(string? v) => Seen.Ran(v);
                [Grpc] [Get("def/{v=hello}")] public Task<Outcome<int>> Def(string v) => Seen.Ran(v);
                [Grpc] [Get("defint/{v=3}")] public Task<Outcome<int>> DefInt(int v) => Seen.Ran(v);
                [Grpc] [Get("defbad/{v:int=abc}")] public Task<Outcome<int>> DefBad(int v) => Seen.Ran(v);
                [Grpc] [Get("defdec/{v:decimal=1e2}")] public Task<Outcome<int>> DefDec(decimal v) => Seen.Ran(v);
                [Grpc] [Get("defesc/{v={{x}}}")] public Task<Outcome<int>> DefEsc(string v) => Seen.Ran(v);
                [Grpc] [Get("mid/{a=1}/x")] public Task<Outcome<int>> Mid(int a) => Seen.Ran(a);
                [Grpc] [Get("file/{name}.{ext?}")] public Task<Outcome<int>> File(string name, string? ext) => Seen.Ran(name, ext);
                [Grpc] [Get("qn")] public Task<Outcome<int>> Qn(int? n, string? s, bool? b, DateOnly? d, IReadOnlyList<string> many) => Seen.Ran(n, s, b, d, many);
                [Grpc] [Get("qs")] public Task<Outcome<int>> Qs(string s) => Seen.Ran(s);

                [Authorize] [Grpc] [RequirePermission("notes.read")] [Get("gateonly/{tenantId=22222222-2222-2222-2222-222222222222}")]
                public Task<Outcome<int>> GateOnly(int size) => Seen.Ran(size);

                [Authorize] [Grpc] [RequirePermission("notes.read")] [Get("gateopt/{tenantId?}")]
                public Task<Outcome<int>> GateOpt(int size) => Seen.Ran(size);
            }
        }
        """;

    private sealed record Case(string Action, string Url, string Values, string Refuse = "");

    private sealed class Holder
    {
        public OperationScript Script { get; set; } = new();
        public GateVerdicts Verdicts { get; set; } = new();
    }

    private static Case Q(string method, string url, string values = "") => new("QaController_" + method, "qa/" + url, values);

    private static IEnumerable<Case> Cases()
    {
        yield return new("QueriesController_Defaulted", "queries/defaulted", "");
        yield return Q("F1a", "f1a");
        yield return Q("F1a", "f1a?page=", "page=");
        yield return Q("F1b", "f1b");
        yield return Q("F1c", "f1c");
        yield return Q("F1d", "f1d");
        yield return Q("F1e", "f1e");

        const string noted = "GuardedController_Noted";
        var bad = "tenantId=" + G + "&id=abc&size=3";
        var good = "tenantId=" + G + "&id=" + G + "&size=3";
        foreach (var refuse in new[] { "permission", "reach", "" })
            yield return new(noted, "guarded/t/" + G + "/n/abc?size=3", bad, refuse);
        yield return new(noted, "guarded/t/" + G + "/n/" + G + "?size=3", good, "permission");
        yield return new(noted, "guarded/t/" + G + "/n/" + G + "?size=0", "tenantId=" + G + "&id=" + G + "&size=0", "permission");
        yield return new(noted, "guarded/t/abc/n/" + G + "?size=3", "tenantId=abc&id=" + G + "&size=3", "permission");
        yield return new(noted, "guarded/t/" + G + "/n?size=3", "tenantId=" + G + "&size=3", "permission");
        yield return new("GuardedController_Free", "guarded/free/abc?size=3", "id=abc&size=3", "authorizer");

        foreach (var (u, v) in new[] { ("1e2", "1e2"), ("1,000", "1,000"), ("%2B5", "+5"), ("5-", "5-"), ("%205", " 5"), ("2.5", "2.5") })
        {
            yield return Q("Dec", "dec/" + u, "v=" + v);
            yield return Q("CapDec", "capdec/" + u, "v=" + v);
        }

        yield return Q("Cap", "cap/5", "v=5");
        yield return Q("Cap", "cap/x", "v=x");
        yield return Q("Cap", "cap/%205", "v= 5");
        yield return Q("CapReq", "capreq");
        yield return Q("CapReq", "capreq/a", "v=a");
        yield return Q("CapReq", "capreq/", "v=");
        yield return Q("Dbl", "dbl/NaN", "v=NaN");
        yield return Q("Dbl", "dbl/1,000", "v=1,000");
        yield return Q("Flt", "flt/1e39", "v=1e39");
        yield return Q("Dt", "dt/12:00", "v=12:00");
        yield return Q("Dt", "dt/2026-01-02T03:04:05%2B02:00", "v=2026-01-02T03:04:05+02:00");
        yield return Q("Bl", "bl/TRUE", "v=TRUE");
        yield return Q("Bl", "bl/yes", "v=yes");
        yield return Q("Req", "req");
        yield return Q("Req", "req/", "v=");

        yield return Q("Catch", "catch");
        yield return Q("Catch", "catch/a/b", "v=a/b");
        yield return Q("CatchReq", "catchreq");
        yield return Q("CatchReq", "catchreq/", "v=");
        yield return Q("CatchInt", "catchint");
        yield return Q("CatchInt", "catchint/5", "v=5");
        yield return Q("CatchPlain", "catchplain");
        yield return Q("CatchDec", "catchdec");
        yield return Q("CatchInt", "catchint/", "v=");
        yield return Q("CatchInt", "catchint/x", "v=x");
        yield return Q("CatchDec", "catchdec/2.5", "v=2.5");
        yield return Q("CatchDec", "catchdec/", "v=");
        yield return Q("CatchNn", "catchnn");
        yield return Q("CatchIDef", "catchidef");
        yield return Q("CatchDef", "catchdef");
        yield return Q("CatchDef", "catchdef/", "v=");

        foreach (var method in new[] { "Opt", "OptInt", "OptPlain", "OptDec", "OptReq" })
        {
            yield return Q(method, method.ToLowerInvariant());
            yield return Q(method, method.ToLowerInvariant() + "/", "v=");
        }

        yield return Q("Def", "def");
        yield return Q("Def", "def/", "v=");
        yield return Q("DefInt", "defint");
        yield return Q("DefInt", "defint/", "v=");
        yield return Q("DefBad", "defbad");
        yield return Q("DefDec", "defdec");
        yield return Q("DefEsc", "defesc");
        yield return Q("Mid", "mid/x");
        yield return Q("Mid", "mid/2/x", "a=2");
        yield return Q("File", "file/a", "name=a");
        yield return Q("File", "file/a.txt", "name=a&ext=txt");

        yield return Q("Qn", "qn?n=&s=&b=&d=", "n=&s=&b=&d=");
        yield return Q("Qn", "qn?n=%205", "n= 5");
        yield return Q("Qn", "qn?n=%2B5", "n=+5");
        yield return Q("Qn", "qn?s=a&S=b", "s=a&S=b");
        yield return Q("Qn", "qn?many=", "many=");
        yield return Q("Qn", "qn?many=a&many=", "many=a&many=");
        yield return Q("Qn", "qn?d=12:00", "d=12:00");
        yield return Q("Qn", "qn?n=5&n=", "n=5&n=");
        yield return Q("Qn", "qn?s=%20", "s= ");
        yield return Q("Qs", "qs");
        yield return Q("Qs", "qs?s=", "s=");

        yield return Q("GateOnly", "gateonly?size=1", "size=1");
        yield return Q("GateOnly", "gateonly/abc?size=1", "tenantId=abc&size=1");
        yield return Q("GateOnly", "gateonly?size=1", "size=1") with { Refuse = "permission" };
        yield return Q("GateOnly", "gateonly/?size=1", "tenantId=&size=1");
        yield return Q("GateOpt", "gateopt?size=1", "size=1");
    }

    [Fact]
    public async Task Compare()
    {
        var run = OperationCallFixture.Generate(
            ArgumentHost.Source + Extra, BuildProperties.None,
            new ProtocolGenerator(), new JsonCodecGenerator(), new ApiGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratedFixture.Load(run);
        Type Host(string name) => assembly.GetType("Shop." + name, true)!;

        var holder = new Holder();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<IAdmissionStage, OpenAdmissionStage>();
        builder.Services.AddSingleton<IAuthenticator>(new EndpointRuntimeHarness.StubAuthenticator(ArgumentRun.User));
        builder.Services.AddTransient(_ => holder.Script);
        builder.Services.AddTransient(_ => holder.Verdicts);
        builder.Services.AddTransient(Host("Access"));
        builder.Services.AddTransient(Host("Trail"));
        builder.Services.AddTransient(typeof(IAuthorizer), Host("Authorizer"));
        await using var app = builder.Build();
        app.Use(async (context, next) =>
        {
            OperationScript.Current = holder.Script;
            await next(context);
        });
        EndpointRuntimeHarness.MapApi(assembly, app);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient();

        foreach (var one in Cases())
        {
            var refused = one.Refuse.Split(',', StringSplitOptions.RemoveEmptyEntries);
            holder.Script = new OperationScript();
            holder.Verdicts = new GateVerdicts();
            holder.Verdicts.Refused.UnionWith(refused);
            string rest;
            using (var answer = await client.GetAsync(new Uri(address + "/api/v1/" + one.Url)))
            {
                var body = await answer.Content.ReadAsStringAsync();
                rest = (int)answer.StatusCode + " " + (answer.IsSuccessStatusCode ? "" : Error(body)) + " " + Log(holder.Script);
            }

            var script = new OperationScript();
            var verdicts = new GateVerdicts();
            verdicts.Refused.UnionWith(refused);
            var context = OperationCallFixture.Context(script, ArgumentRun.User, services => services
                .AddSingleton(verdicts)
                .AddSingleton(Host("Access"))
                .AddSingleton(Host("Trail"))
                .AddSingleton(typeof(IAuthorizer), Host("Authorizer")));
            var values = one.Values.Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Split('=', 2))
                .GroupBy(x => x[0], StringComparer.Ordinal)
                .ToDictionary(x => x.Key, x => new StringValues(x.Select(y => y[1]).ToArray()), StringComparer.Ordinal);
            var method = OperationCallFixture.Find(assembly, one.Action);
            Assert.NotNull(method);
            var result = await (Task<CallResult>)method.Invoke(
                null, [context, new OperationRequest(values, null), CancellationToken.None])!;
            var call = result.Status + " " + result.Text + " " + Log(script);

            output.WriteLine($"QA| {one.Action} | refuse=[{one.Refuse}] | REST {one.Url} => {rest} | CALL {{{one.Values}}} => {call}");
        }

        await app.StopAsync();
    }

    private static string Log(OperationScript script) =>
        "[" + string.Join("; ", script.Log.Where(x => x != "controller").Select(x => x.Replace(ArgumentRun.User, "U").Replace(G, "G"))) + "]";

    private static string Error(string body)
    {
        if (body.Length == 0) return "";
        using var document = JsonDocument.Parse(body);
        return document.RootElement.TryGetProperty("error", out var error) ? error.GetString()! : body;
    }
}
