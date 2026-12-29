using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-220 QA): run on the base and on the head generator, one line per case, then compared.
public sealed class QaProbeTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace QaProbe
        {
            public sealed record Thing(Guid Id);
            public static class ThingView { public static string Render(Thing t) => ""; }
            public sealed record Line(string Label);
            public sealed record Patch(string Title, IReadOnlyList<string> Tags, IReadOnlyList<string>? Labels,
                [property: McpConfiguredMap] ConfiguredFieldMap? Fields);
            public sealed class Dup
            {
                public Dup(string name, string NAME) { Name = name; }
                public string Name { get; }
            }
            public record struct Small(int A);
            public record Parent(string Name);
            public sealed record Child(string Name) : Parent(Name);

            public sealed class ThingController
            {
                [McpTool("thing.read", Description = "d", Mask = "m", View = typeof(ThingView)/*named*/)]
                public Task<Outcome<Thing>> Read(/*parameters*/) => throw new NotImplementedException();
            }

            [McpToolHost]
            public partial class Host : McpHost;
        }
        """;

    // Arguments entries are separated by ';'.
    private static readonly (string Id, string Parameters, string Arguments)[] Cases =
    [
        ("C0", "Guid id", ""), ("C1", "Patch patch", ""), ("C2", "[CurrentUser] Guid user, string name", ""),
        ("C3", "string name, CancellationToken ct", ""), ("C4", "[CurrentPat] McpCaller pat, string name", ""),
        ("K01", "Guid id", "id ="), ("K02", "string? name", "name ="), ("K03", "int count", "count ="),
        ("K04", "Guid? id", "id ="), ("K05", "IReadOnlyList<string> tags", "tags ="),
        ("K06", "List<Guid> ids", "ids ="), ("K07", "Clearable<Guid> owner", "owner ="),
        ("K08", "DateTime? since", "since ="), ("K09", "StrictNumeric<int> quota", "quota ="),
        ("K10", "IReadOnlyList<Line> lines", "lines ="), ("K11", "Patch patch", "patch.Title ="),
        ("K12", "Patch patch", "patch.Tags ="), ("K13", "Patch patch", "patch.Labels ="),
        ("K14", "Patch patch", "patch.Fields ="),
        ("U1", "Patch patch", "patch ="), ("U2", "Patch patch", "patch.Nope ="),
        ("U3", "[CurrentUser] Guid user, string name", "user ="),
        ("U4", "[CurrentPat] McpCaller pat, string name", "pat ="),
        ("U5", "string name, CancellationToken ct", "ct ="), ("U6", "Patch patch", "patch.title ="),
        ("D1", "Guid id", "id =;id = key"), ("D2", "Guid id", "id = key;id ="),
        ("O1", "System.Uri address, string name", "name ="), ("O2", "Patch patch, System.Uri address", "patch ="),
        ("O3", "CancellationToken a, CancellationToken b", "a ="),
        ("O4", "[CurrentUser][CurrentPat] Guid both", "both ="), ("O5", "System.Uri address", "address ="),
        ("R01", "[CurrentUser] string u, dynamic d", ""), ("R02", "[CurrentUser] string u, IReadOnlyList<dynamic> d", ""),
        ("R03", "[CurrentUser] string u, List<int[]> d", ""),
        ("R04", "[CurrentUser] string u, IReadOnlyList<(int, string)> d", ""),
        ("R05", "ref Guid id", ""), ("R06", "out string s", ""), ("R07", "params string[] xs", ""),
        ("R08", "Guid id, in CancellationToken ct", ""), ("R09", "Dup body", ""), ("R10", "Small? body", ""),
        ("R11", "[CurrentUser] string u, Missing m", ""), ("R12", "Patch patch, Patch again", ""),
        ("R13", "Child body", ""), ("R14", "IReadOnlyList<string>? a, [CurrentPat] object pat", ""),
        ("R15", "Small body", ""), ("R16", "(int, string) pair", ""), ("R17", "IReadOnlyList<(int A, string B)> rows", ""),
        ("R18", "object anything", ""), ("R19", "Line[] lines", ""),
    ];

    [Fact]
    public void Probe()
    {
        foreach (var (id, parameters, arguments) in Cases)
        {
            var named = arguments.Length == 0
                ? ""
                : ", Arguments = new[] { "
                    + string.Join(", ", arguments.Split(';').Select(a => "\"" + a + "\"")) + " }";
            string told;
            try
            {
                var compilation = GeneratorCompileHarness.Compile(
                    "QaProbe",
                    Source.Replace("/*named*/", named, StringComparison.Ordinal)
                        .Replace("/*parameters*/", parameters, StringComparison.Ordinal),
                    McpGoldenReferences.All(), uniqueName: false);
                var run = GeneratorCompileHarness.Run(
                    compilation, new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
                var thrown = run.Result.Results.Where(r => r.Exception is not null)
                    .Select(r => r.Exception!.GetType().Name).ToArray();
                var tools = run.Result.Results[0].Exception is null
                    ? string.Concat(run.Result.Results[0].GeneratedSources
                        .Where(s => s.HintName == "ApiLite.McpTools.g.cs").Select(s => s.SourceText.ToString()))
                    : "";
                var wrapper = tools.Contains("ReadTool", StringComparison.Ordinal) || tools.Contains("thing.read")
                    ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tools)))[..12]
                    : "none";
                var errors = run.Output.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error);
                var diagnostics = string.Join(" || ", run.Diagnostics
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .Select(d => d.Id + " " + Short(d.GetMessage(System.Globalization.CultureInfo.InvariantCulture))));
                told = $"threw={(thrown.Length == 0 ? "no" : string.Join(",", thrown))} wrapper={wrapper} "
                    + $"outputErrors={errors} diag=[{diagnostics}]";
            }
            catch (Exception e)
            {
                told = "harness-threw " + e.GetType().Name + " " + Short(e.Message);
            }

            Console.WriteLine($"QAPROBE {id} ({parameters}) [{arguments}] {told}");
        }
    }

    private static string Short(string text)
    {
        var flat = text.Replace('\n', ' ').Replace('\r', ' ');
        return flat.Length > 170 ? flat[..170] : flat;
    }
}
