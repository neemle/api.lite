namespace Neemle.ApiLite.Tests;

internal static class SweepMcp
{
    internal static readonly (string Name, string Type)[] Tools =
    [
        ("guid", "Guid"), ("maybeguid", "Guid?"), ("str", "string"), ("maybestr", "string?"), ("int", "int"),
        ("maybeint", "int?"), ("double", "double"), ("maybedouble", "double?"), ("bool", "bool"),
        ("maybebool", "bool?"), ("date", "DateTime?"), ("strs", "IReadOnlyList<string>?"),
        ("guids", "IReadOnlyList<Guid>?"), ("cguid", "Clearable<Guid>"), ("cint", "Clearable<int>"),
        ("sint", "StrictNumeric<int>"), ("sdouble", "StrictNumeric<double>"), ("lines", "IReadOnlyList<Line>?"),
    ];

    private static readonly string Declared = string.Concat(Tools.Select(t => $$"""

                [McpTool("sweep.{{t.Name}}", Description = "{{t.Name}}", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> T{{t.Name}}({{t.Type}} value) => Ran.Saw();
        """));

    internal static readonly string Source = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace SweepTools
        {
            public static class Ran
            {
                public static int Times;

                public static Task<Outcome<Done>> Saw()
                {
                    Times++;
                    return Task.FromResult(Outcome<Done>.Ok(new Done("ran")));
                }
            }

            public sealed record Done(string Seen);

            public static class DoneView
            {
                public static string Render(Done done) => done.Seen;
            }

            public sealed record Line(int Count, double? Weight = null);

            public sealed record Part([property: Required] string Label);

            public sealed record Doc(
                Guid Owner, double Wide, [property: Valid] List<Part>? Parts = null,
                [property: McpConfiguredMap] IReadOnlyDictionary<string, object?>? Fields = null);

            public sealed class SweepController
            {
                [McpTool("sweep.doc", Description = "doc", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Keep(Doc body) => Ran.Saw();

                [McpTool("sweep.alias", Description = "alias", Mask = "Refused", View = typeof(DoneView),
                    Arguments = ["id = id | thingId"])]
                public Task<Outcome<Done>> Find(Guid id) => Ran.Saw();
        """ + Declared + """

            }

            [McpToolHost]
            public partial class SweepMcpHost : McpHost
            {
                protected override IReadOnlyList<McpToolSpec> Catalogue => GeneratedCatalogue();

                protected override Task<string>? Dispatch(
                    string name, IServiceProvider services, McpCaller caller, string id, Guid userId,
                    System.Text.Json.JsonElement arguments) =>
                    GeneratedTool(name, services, caller, id, userId, arguments);
            }
        }
        """;
}
