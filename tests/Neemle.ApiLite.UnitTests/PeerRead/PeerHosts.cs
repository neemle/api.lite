namespace Neemle.ApiLite.Tests;

// The host sources of the peer-read tests and the values a stand-in peer supplies to them. A "twin" is the same host
// with the peer's text written in source and no peer.
internal static class PeerHosts
{
    public const string Constants = """
        namespace Wire
        {
            public static class Peer
            {
                public const string A = "a";
                public const int N = 3;
                public const bool Yes = true;
                public const string Format = "uuid";

                public static class Limits
                {
                    public const int Max = 7;
                }
            }

            public enum Colors { Red, Blue }
        }
        """;

    private const string Usings = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;


        """;

    public static string Host(string declarations, string actions, string tools = "") => Usings + $$"""
        namespace Wire
        {
            public sealed record Row(int A);

            public static class RowView
            {
                public static string Render(Row row) => "row";
            }

            {{declarations}}

            [ApiController("rows")]
            public sealed class Rows
            {
                {{actions}}
            }

            public sealed class Tools
            {
                {{tools}}
            }
        }
        """;

    public static string Action(string verb, string name, string parameters) =>
        $"[{verb}(\"{name.ToLowerInvariant()}\")] public Task<Outcome<Row>> {name}({parameters}) => "
        + "throw new NotImplementedException();\n";

    // A described tool: its whole catalogue entry is generated, the body members' own [ApiParam] included.
    public static string Tool(string name, string parameters) =>
        $"[McpTool(\"rows.{name.ToLowerInvariant()}\", Description = \"d\", Mask = \"m\", View = typeof(RowView))] "
        + $"public Task<Outcome<Row>> {name}({parameters}) => throw new NotImplementedException();\n";

    // [ApiParam] with the given arguments on a query parameter and, where asked, on a member of a body that a REST
    // action and a tool both take (a member-level [ApiParam] is published by the tool alone: APILITE014 without it).
    public static string Described(string arguments, string type, bool members)
    {
        var action = Action("Get", "Find", $"[ApiParam({arguments})] {type} value");
        if (!members) return Host("", action);
        var declarations = $"public sealed record Body([property: ApiParam({arguments})] {type} Value);";
        return Host(declarations, action + Action("Post", "Add", "Body body"), Tool("Make", "Body body"));
    }
}
