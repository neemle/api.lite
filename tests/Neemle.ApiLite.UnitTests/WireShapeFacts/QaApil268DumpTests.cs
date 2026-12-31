using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// QA APIL-268, throwaway: writes what REST's endpoint and OpenAPI generators emit for the default spellings
// RequiredMembers reads, so that the base head and the PR head can be compared. Uses nothing the base lacks.
public sealed class QaApil268DumpTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Dump
        {
            public struct Spot { public int X { get; set; } }
            public sealed class Set
            {
                public int? A { get; set; } = null;
                public int? B { get; set; } = default;
                public int? C { get; set; }
                public string? D { get; set; } = null;
                public string E { get; set; } = null!;
                public string F { get; set; } = default!;
                public Optional<int> G { get; set; } = default;
                public Clearable<int> H { get; set; } = default;
                public StrictNumeric<int> I { get; set; }
                public int J { get; set; } = default;
                public Guid L { get; set; } = default;
                public DateTime M { get; set; }
                public Optional<string> N { get; set; } = default;
                public Spot O { get; set; } = default;
                public Spot? P { get; set; } = default;
                public string Q { get; set; } = "";
                public List<Optional<int>> R { get; set; } = default!;
                public int? S { get; set; } = (int?)null;
                public McpFragmentValue<int> T { get; set; } = default!;
            }
            public sealed class Built
            {
                public Built() { X = null; Y = default; Z = default!; W = default; V = default; }
                public int? X { get; set; }
                public int Y { get; set; }
                public string Z { get; set; }
                public Guid W { get; set; }
                public Optional<int> V { get; set; }
            }
            public sealed record Positional(
                int A = default, int? B = null, Optional<int> C = default, Guid D = default, DateTime? E = default,
                string? F = null, string G = null!, Spot H = default, Clearable<int> I = default);

            [ApiController("dump")]
            public sealed class DumpController
            {
                [Post("set")] public Task<Outcome<Set>> One(Set body) => Task.FromResult(Outcome<Set>.Ok(body));
                [Post("built")] public Task<Outcome<Built>> Two(Built body) =>
                    Task.FromResult(Outcome<Built>.Ok(body));
                [Post("positional")] public Task<Outcome<Positional>> Three(Positional body) =>
                    Task.FromResult(Outcome<Positional>.Ok(body));
            }
        }
        """;

    [Fact]
    public void Dump_what_rest_emits()
    {
        var target = Environment.GetEnvironmentVariable("APIL268_DUMP");
        Assert.False(string.IsNullOrEmpty(target));
        var compilation = GeneratorCompileHarness.Compile(
            "Dump", Source, GeneratorCompileHarness.PlatformReferences(), uniqueName: false);
        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator(), new OpenApiGenerator());
        var text = run.Text("ApiLite.Endpoints.g.cs") + "\n-----\n" + run.Text("ApiLite.OpenApi.g.cs");
        Assert.Contains("Dump", text, StringComparison.Ordinal);
        File.WriteAllText(target!, text);
    }
}
