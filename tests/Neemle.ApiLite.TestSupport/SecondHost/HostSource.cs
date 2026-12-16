namespace Neemle.ApiLite.Tests;

internal static class HostSource
{
    internal const string Caller = "11111111-1111-1111-1111-111111111111";

    private const string Declarations = """
        [assembly: ApiLiteModel("%Root%", typeof(Guid), typeof(%Access%), Reach = nameof(%Access%.%ReachRoot%),
            Permission = nameof(%Access%.%PermissionRoot%))]
        [assembly: ApiLiteModel("%Child%", typeof(Guid), typeof(%Access%), Reach = nameof(%Access%.%ReachChild%),
            Parent = "%Root%", ParentOf = nameof(%Access%.%ParentOfChild%))]
        [assembly: ApiLiteModel("noteId", typeof(Guid), typeof(%Access%))]
        [assembly: ApiLiteGate(typeof(%RootGate%Attribute), Model = "%Root%", Method = nameof(%Access%.%GateRoot%))]
        [assembly: ApiLiteGate(typeof(%ChildGate%Attribute), Model = "%Child%", Method = nameof(%Access%.%GateChild%))]
        [assembly: ApiLiteFacts(typeof(%Facts%))]
        [assembly: ApiLiteDenialAudit(typeof(%Audit%), nameof(%Audit%.Record))]

        """;

    private const string KeyedDeclaration = """
        [assembly: ApiLiteModel("%KeyToken%", typeof(string), typeof(%Access%), Reach = nameof(%Access%.%ReachKey%),
            Parent = "%Root%", ParentOf = nameof(%Access%.%ParentOfKey%))]

        """;

    internal const string Types = """
        public sealed class %RootGate%Attribute : Attribute { }

        public sealed class %ChildGate%Attribute : Attribute { }

        public sealed class %Access%
        {
            public List<string> Calls { get; } = [];
            public bool Granted { get; set; } = true;
            public bool Permitted { get; set; } = true;
            public bool StageAdmits { get; set; } = true;
            public Guid? Parent { get; set; }

            public Task<bool> %ReachRoot%(Guid caller, Guid id) => Ask("reach:root:" + id, Granted);
            public Task<bool> %ReachChild%(Guid caller, Guid id) => Ask("reach:child:" + id, Granted);
            public Task<bool> %GateRoot%(Guid caller, Guid id) => Ask("gate:root:" + id, Granted);
            public Task<bool> %GateChild%(Guid caller, Guid id) => Ask("gate:child:" + id, Granted);
            public Task<bool> %PermissionRoot%(Guid caller, Guid id, string permission) =>
                Ask("perm:root:" + id + ":" + permission, Permitted);

            public Task<Guid?> %ParentOfChild%(Guid id)
            {
                Calls.Add("parentof:child:" + id);
                return Task.FromResult(Parent);
            }
        %KeyedAccess%
            private Task<bool> Ask(string call, bool answer)
            {
                Calls.Add(call);
                return Task.FromResult(answer);
            }
        }

        public sealed class %Facts%
        {
            private static readonly object Key = new();

            public Guid? %RootFact% { get; set; }
            public Guid? %ChildFact% { get; set; }
            public Guid? NoteId { get; set; }
        %KeyedFact%
            public string Describe() => %RootFact% + ":" + %ChildFact%%KeyedDescribe%;

            public static %Facts% Of(HttpContext ctx)
            {
                if (ctx.Items.TryGetValue(Key, out var stored) && stored is %Facts% facts) return facts;
                var created = new %Facts%();
                ctx.Items[Key] = created;
                return created;
            }
        }

        public sealed class %Audit%
        {
            public List<string> Rows { get; } = [];

            public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid %Root%)
            {
                Rows.Add($"{actor}|{entityType}|{entityId}|{attempted}|{%Root%}");
                return Task.CompletedTask;
            }
        }

        public sealed class %Stage%(%Access% access) : IAdmissionStage
        {
            public ValueTask<bool> AdmitAsync(HttpContext ctx)
            {
                access.Calls.Add("stage:" + %Facts%.Of(ctx).Describe());
                return ValueTask.FromResult(access.StageAdmits);
            }
        }

        public sealed class %Authorizer%(%Access% access) : IAuthorizer
        {
            public Task<bool> HasPermissionAsync(string userId, string permission)
            {
                access.Calls.Add("authorizer:" + permission);
                return Task.FromResult(access.Permitted);
            }
        }

        """;

    private const string KeyedAccess = """

            public Task<bool> %ReachKey%(Guid caller, string id) => Ask("reach:key:" + id, Granted);

            public Task<Guid?> %ParentOfKey%(string id)
            {
                Calls.Add("parentof:key:" + id);
                return Task.FromResult(Parent);
            }

        """;

    private const string RestRoutes = """
        [ApiController]
        public sealed class %Key%RestController
        {
            private static Task<IResult> Seen(HttpContext ctx) =>
                Task.FromResult(Results.Text("ran:" + %Facts%.Of(ctx).Describe(), "text/plain"));

            [Authorize] [Get("root/{%Root%}")]
            public Task<IResult> Root(Guid %Root%, HttpContext ctx) => Seen(ctx);
            [Authorize] [%RootGate%] [Get("rootgate/{%Root%}")]
            public Task<IResult> RootGate(Guid %Root%, HttpContext ctx) => Seen(ctx);
            [Authorize] [Get("child/{%Child%}")]
            public Task<IResult> Child(Guid %Child%, HttpContext ctx) => Seen(ctx);
            [Authorize] [%ChildGate%] [Get("childgate/{%Child%}")]
            public Task<IResult> ChildGate(Guid %Child%, HttpContext ctx) => Seen(ctx);
            [Authorize] [RequirePermission("p.read")]
            [AuditPermissionDenial("item", "read", EntityIdRouteParameter = "item")]
            [Get("rootperm/{%Root%}/{item}")]
            public Task<IResult> RootPerm(Guid %Root%, Guid item, HttpContext ctx) => Seen(ctx);
            [Authorize] [RequirePermission("p.read")] [Get("childperm/{%Child%}")]
            public Task<IResult> ChildPerm(Guid %Child%, HttpContext ctx) => Seen(ctx);
            [Authorize] [Get("plain")]
            public Task<IResult> Plain(HttpContext ctx) => Seen(ctx);
            [Authorize] [Get("note/{noteId}")]
            public Task<IResult> Note(Guid noteId, HttpContext ctx) => Seen(ctx);
            [Authorize] [RequirePermission("p.read")] [Get("noteperm/{noteId}")]
            public Task<IResult> NotePerm(Guid noteId, HttpContext ctx) => Seen(ctx);
        %KeyedRoutes%
        }
        """;

    private const string KeyedRoutes = """

            [Authorize] [Get("key/{%KeyToken%}")]
            public Task<IResult> Keyed(string %KeyToken%, HttpContext ctx) => Seen(ctx);
            [Authorize] [RequirePermission("p.read")]
            [AuditPermissionDenial("item", "read", EntityIdRouteParameter = "item")]
            [Get("keyperm/{%KeyToken%}/{item}")]
            public Task<IResult> KeyedPerm(string %KeyToken%, Guid item, HttpContext ctx) => Seen(ctx);
        """;

    private const string McpHead = """
        namespace %Key%Mcp
        {
            public sealed record Thing(Guid Id, string Name);

            public static class ThingView
            {
                public static string Render(Thing thing) => thing.Name;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson() : System.Text.Json.Serialization.JsonSerializerContext(null)
            {
                public static ThingJson Default { get; } = new();

                protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;

                public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) => null;

                public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing> Thing =>
                    (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing>)
                        System.Text.Json.JsonSerializerOptions.Default.GetTypeInfo(typeof(Thing));
            }

            public static class Act
            {
                public static int Ran;

                public static Task<Outcome<Thing>> Run()
                {
                    Ran++;
                    return Task.FromResult(Outcome<Thing>.Ok(new Thing(Guid.Empty, "ran")));
                }
            }

            [McpToolHost]
            public partial class %Key%Host : McpHost;

            [Authorize]
            public class %Key%Tools
            {
        """;

    private const string McpTools = """
                [McpAccess(McpAccessClass.Bound, Model = "%Root%", Arg = "%Root%")]
                [McpTool("root", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> Root(Guid %Root%) => Act.Run();

                [%RootGate%]
                [McpAccess(McpAccessClass.Bound, Model = "%Root%", Arg = "%Root%")]
                [McpTool("rootgate", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> RootGate(Guid %Root%) => Act.Run();

                [McpAccess(McpAccessClass.Bound, Model = "%Child%", Arg = "%Child%")]
                [McpTool("child", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> Child(Guid %Child%) => Act.Run();

                [%ChildGate%]
                [McpAccess(McpAccessClass.Bound, Model = "%Child%", Arg = "%Child%")]
                [McpTool("childgate", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> ChildGate(Guid %Child%) => Act.Run();

                [RequirePermission("p.read")]
                [AuditPermissionDenial("item", "read", EntityIdRouteParameter = "item")]
                [McpAccess(McpAccessClass.Bound, Model = "%Root%", Arg = "%Root%")]
                [McpTool("rootperm", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> RootPerm(Guid %Root%, Guid item) => Act.Run();

                [RequirePermission("p.read")]
                [McpAccess(McpAccessClass.Bound, Model = "%Child%", Arg = "%Child%")]
                [McpTool("childperm", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> ChildPerm(Guid %Child%) => Act.Run();

                [McpAccess(McpAccessClass.Unscoped, Reason = "names no model")]
                [McpTool("plain", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> Plain() => Act.Run();

                [McpAccess(McpAccessClass.Bound, Model = "noteId", Arg = "noteId")]
                [McpTool("note", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> Note(Guid noteId) => Act.Run();

                [RequirePermission("p.read")]
                [McpAccess(McpAccessClass.Bound, Model = "noteId", Arg = "noteId")]
                [McpTool("noteperm", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> NotePerm(Guid noteId) => Act.Run();
        %KeyedTools%
            }
        }
        """;

    private const string KeyedTools = """

                [McpAccess(McpAccessClass.Bound, Model = "%KeyToken%", Arg = "%KeyToken%")]
                [McpTool("keyed", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> Keyed(string %KeyToken%) => Act.Run();

                [RequirePermission("p.read")]
                [AuditPermissionDenial("item", "read", EntityIdRouteParameter = "item")]
                [McpAccess(McpAccessClass.Bound, Model = "%KeyToken%", Arg = "%KeyToken%")]
                [McpTool("keyperm", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> KeyedPerm(string %KeyToken%, Guid item) => Act.Run();
        """;

    private const string KeyedFact = "    public string? %KeyFact% { get; set; }\n";

    private const string Tool = "Mask = \"Masked\", View = typeof(ThingView), Serialized = typeof(ThingJson)";

    internal static string Rest(HostShape shape, bool keyed = false) =>
        Fill(ModelRestHosts.Usings + Models(keyed) + Types + RestRoutes, shape, keyed);

    internal static string Mcp(HostShape shape, bool keyed = false) =>
        Fill(ModelRestHosts.Usings + Models(keyed) + Types + McpHead + McpTools, shape, keyed)
            .Replace("%Tool%", Tool, StringComparison.Ordinal);

    internal static string Fill(string template, HostShape shape, bool keyed)
    {
        var text = template
            .Replace("%KeyedAccess%", keyed ? KeyedAccess : "", StringComparison.Ordinal)
            .Replace("%KeyedFact%", keyed ? KeyedFact : "", StringComparison.Ordinal)
            .Replace("%KeyedDescribe%", keyed ? " + \":\" + %KeyFact%" : "", StringComparison.Ordinal)
            .Replace("%KeyedRoutes%", keyed ? KeyedRoutes : "", StringComparison.Ordinal)
            .Replace("%KeyedTools%", keyed ? KeyedTools : "", StringComparison.Ordinal);
        foreach (var (value, name) in shape.Pairs().OrderByDescending(pair => pair.Name.Length))
            text = text.Replace("%" + name + "%", value, StringComparison.Ordinal);
        return text;
    }

    private static string Models(bool keyed) => Declarations + (keyed ? KeyedDeclaration : "");
}
