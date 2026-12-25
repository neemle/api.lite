using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;

namespace Neemle.ApiLite.Tests;

internal sealed class CurrentUserHost : IAsyncDisposable
{
    internal const string Root = "/api/v1/who/";

    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;

        [assembly: ApiLiteModel("parcelId", typeof(Guid), typeof(ParcelAccess), Reach = nameof(ParcelAccess.Reach))]
        [assembly: ApiLiteModel("docId", typeof(Guid), typeof(DocAccess), Permission = nameof(DocAccess.Permit))]
        [assembly: ApiLiteModel("noteId", typeof(Guid), typeof(NoteAccess))]
        [assembly: ApiLiteGate(typeof(OwnedAttribute), Model = "parcelId", Method = nameof(ParcelAccess.Owns))]
        [assembly: ApiLiteDenialAudit(typeof(NoteAudit), nameof(NoteAudit.Record))]
        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "p.read")]

        public sealed class OwnedAttribute : Attribute { }

        public sealed class ParcelAccess
        {
            public List<string> Calls { get; } = [];

            public Task<bool> Reach(Guid caller, Guid id) => Ask("Reach:" + caller);

            public Task<bool> Owns(Guid caller, Guid id) => Ask("Owns:" + caller);

            private Task<bool> Ask(string call)
            {
                Calls.Add(call);
                return Task.FromResult(true);
            }
        }

        public sealed class DocAccess
        {
            public List<string> Calls { get; } = [];

            public Task<bool> Permit(Guid caller, Guid id, string permission)
            {
                Calls.Add("Permit:" + caller);
                return Task.FromResult(true);
            }
        }

        public sealed class NoteAccess;

        public sealed class NoteAudit
        {
            public List<string> Calls { get; } = [];

            public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid noteId)
            {
                Calls.Add("Record:" + actor);
                return Task.CompletedTask;
            }
        }

        public static class Marker
        {
            public static List<string> Rows { get; } = [];

            public static Task<IResult> Rest(string what)
            {
                Rows.Add(what);
                return Task.FromResult(Results.Text("ran:" + what, "text/plain"));
            }

            public static Task<Outcome<Row>> Tool(string what)
            {
                Rows.Add(what);
                return Task.FromResult(Outcome<Row>.Ok(new Row(what)));
            }
        }

        public static class Actor
        {
            public static IDisposable EnterUser(Guid userId)
            {
                Marker.Rows.Add("actor:" + userId);
                return new System.IO.MemoryStream();
            }
        }

        public sealed record Row(string Id);

        public static class RowView
        {
            public static string Render(Row row) => "row:" + row.Id;
        }

        [ApiController("who")]
        public sealed class WhoController
        {
            [Get("me")] public Task<IResult> Me([CurrentUser] Guid userId) => Marker.Rest("me:" + userId);

            [Get("name")] public Task<IResult> Name([CurrentUser] string userId) => Marker.Rest("name:" + userId);

            [Authorize] [Get("plain")] public Task<IResult> Plain() => Marker.Rest("plain");

            [RequirePermission("p.read")] [Get("allowed")]
            public Task<IResult> Allowed() => Marker.Rest("allowed");

            [Authorize] [Get("gate/{parcelId}")] public Task<IResult> Gate(Guid parcelId) => Marker.Rest("gate");

            [Authorize] [Owned] [Get("owner/{parcelId}")]
            public Task<IResult> Owner(Guid parcelId) => Marker.Rest("owner");

            [RequirePermission("p.read")] [Get("doc/{docId}")]
            public Task<IResult> Doc(Guid docId) => Marker.Rest("doc");

            [RequirePermission("p.read")] [AuditPermissionDenial("note", "read")] [Get("note/{noteId}")]
            public Task<IResult> Note(Guid noteId) => Marker.Rest("note");

            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("who.mine", Description = "mine", Mask = "Unavailable", View = typeof(RowView))]
            public Task<Outcome<Row>> Mine([CurrentUser] Guid userId) => Marker.Tool("mine:" + userId);

            [Authorize]
            [McpAccess(McpAccessClass.Bound, Model = "parcelId", Arg = "parcelId")]
            [McpTool("who.parcel", Description = "parcel", Mask = "Unavailable", View = typeof(RowView))]
            public Task<Outcome<Row>> Parcel(Guid parcelId) => Marker.Tool("parcel");
        }

        [McpToolHost]
        public partial class WhoMcp : McpHost;
        """;

    private static readonly Lazy<LiveModule> Unscoped = new(() => LiveModule.Compile("CurrentUserLive", Source));

    private static readonly Lazy<LiveModule> Scoped = new(() => LiveModule.Compile(
        "CurrentUserActor", Source,
        new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.ApiLiteActorEnter"] = "global::Actor.EnterUser",
        })));

    private readonly Dictionary<string, object> services = [];

    private LoopbackMcpHost host = null!;

    private HttpClient client = null!;

    private LiveModule module = null!;

    private bool delegated;

    internal List<string> Asked { get; } = [];

    internal bool Granted { get; set; } = true;

    internal static async Task<CurrentUserHost> StartAsync(bool actorScope = false, bool delegated = false)
    {
        var live = new CurrentUserHost { module = (actorScope ? Scoped : Unscoped).Value, delegated = delegated };
        live.Ran().Clear();
        live.host = await LoopbackMcpHost.StartAsync(live.Register, live.module.Map);
        live.client = live.host.Client();
        return live;
    }

    internal List<string> HostChecks() =>
        [.. Asked, .. Calls("ParcelAccess"), .. Calls("DocAccess"), .. Calls("NoteAudit")];

    internal List<string> Ran() => Read("Marker", "Rows", null);

    internal Task<(int Status, string Body, string? Type)> Get(string path, string? user) =>
        Send(new HttpRequestMessage(HttpMethod.Get, Root + path), user);

    internal Task<(int Status, string Body, string? Type)> Tool(string tool, string arguments, string? user) =>
        Send(
            new HttpRequestMessage(HttpMethod.Post, "/mcp")
            {
                Content = new StringContent(McpCallBody.Of(tool, arguments), Encoding.UTF8, "application/json"),
            },
            user);

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }

    private void Register(IServiceCollection registered)
    {
        registered.AddHttpContextAccessor().AddApiLite(options =>
        {
            if (delegated) options.Auth.Use(DelegationFixture.Provider());
        });
        if (delegated) Delegate(registered);
        else registered.AddSingleton<IAuthenticator, SecHeaderAuthenticator>();
        registered.AddSingleton<IAuthorizer>(new Authorizer(this));
        foreach (var type in new[] { "ParcelAccess", "DocAccess", "NoteAccess", "NoteAudit" })
        {
            services[type] = Activator.CreateInstance(module.Assembly.GetType(type)!)!;
            registered.AddSingleton(module.Assembly.GetType(type)!, services[type]);
        }
    }

    private static void Delegate(IServiceCollection registered) => new FakeSchemeScripts()
        .On(DelegationFixture.Jwt, context => Task.FromResult(Delegated(context)))
        .AddTo(registered, DelegationFixture.Jwt);

    private static AuthenticateResult Delegated(HttpContext context) =>
        new SecHeaderAuthenticator().Authenticate(context) is { } subject
            ? FakeSchemeScripts.Success(DelegationFixture.Jwt, ("sub", subject))
            : AuthenticateResult.NoResult();

    private List<string> Calls(string type) => Read(type, "Calls", services[type]);

    private List<string> Read(string type, string property, object? target)
    {
        var declared = module.Assembly.GetType(type)!.GetProperty(property)!;
        return (List<string>)declared.GetValue(target)!;
    }

    private async Task<(int Status, string Body, string? Type)> Send(HttpRequestMessage request, string? user)
    {
        using (request)
        {
            if (user is not null) request.Headers.Add(SecHeaderAuthenticator.Header, user);
            using var response = await client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            return ((int)response.StatusCode, body, response.Content.Headers.ContentType?.MediaType);
        }
    }

    private sealed class Authorizer(CurrentUserHost live) : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission)
        {
            live.Asked.Add(userId + "|" + permission);
            return Task.FromResult(live.Granted);
        }
    }
}
