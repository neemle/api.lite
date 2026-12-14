using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-194: the declared form of McpToolTolerantArmTests.A_scope_that_names_no_class_is_refused. A declared access
// whose first argument names no class (a null the constructor takes as an object, an array it takes whole, a number
// that names no member of the enum, a name it takes as a string) is refused with the one APILITE026, never thrown on.
// The reader of the class is the one the Legacy tenancy declaration shared (ScopeClassName), so the arm the four rows
// reach is the same; the declaration is written against stubs of the attribute types, as the other tolerant rows are.
[Trait("Layer", "Unit")]
public sealed class Batch2TolerantAccessTests
{
    private const string Declarations = """
        using Neemle.ApiLite.Declarations;
        [assembly: ApiLiteModel("tenantId", typeof(System.Guid), typeof(MatrixFixture.AccessService))]

        """;

    // The stubs of the declared attribute types; the first constructor parameter of McpAccessAttribute is the row's.
    private const string Stubs = """

        namespace Neemle.ApiLite.Declarations
        {
            [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
            public sealed class ApiLiteModelAttribute(string token, Type id, Type service) : Attribute
            {
                public string? Reach { get; set; }
                public string? Parent { get; set; }
                public string? ParentOf { get; set; }
            }
        }

        namespace Neemle.ApiLite
        {
            public enum McpAccessClass { Bound, Resolved, Unscoped }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
            public sealed class McpAccessAttribute(PARAMETER) : Attribute
            {
                public TYPE Access { get; } = access;
                public string Model { get; set; } = "";
                public string Arg { get; set; } = "";
                public string Reason { get; set; } = "";
            }
        }

        namespace MatrixFixture
        {
            public sealed class AccessService { }
        }
        """;

    // (label, constructor parameter, argument)
    public static TheoryData<string, string, string> Odd_classes => new()
    {
        { "a null the constructor takes as an object", "object? access", "null" },
        { "an array the constructor takes whole", "int[] access", "new[] { 1 }" },
        { "a number that names no member of the enum", "McpAccessClass access", "(McpAccessClass)7" },
        { "a name the constructor takes as a string", "string access", "\"Bound\"" },
    };

    [Theory(DisplayName = "[APIL-194] a declared access whose first argument names no class is refused as APILITE026 "
                          + "naming the tool, never thrown on")]
    [MemberData(nameof(Odd_classes))]
    public void An_access_that_names_no_class_is_refused(string label, string parameter, string argument)
    {
        var type = parameter.Split(' ')[0];
        const string tool = "        [McpTool(\"thing.read\"";
        var source = NoModel(Source(Named()), Declarations)
            .Replace(tool, $"        [McpAccess({argument}, Reason = \"fixture\")]\n" + tool, StringComparison.Ordinal)
            + Stubs.Replace("PARAMETER", parameter, StringComparison.Ordinal)
                .Replace("TYPE", type, StringComparison.Ordinal);

        var compilation = GeneratorCompileHarness.Compile(
            "McpTolerantAccess", source, GeneratorCompileHarness.FrameworkReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        var diagnostics = run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal)).ToArray();

        var reported = Assert.Single(diagnostics);
        Assert.Equal("APILITE026", reported.Id);
        Assert.Contains("thing.read", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("the class is not Bound, Resolved or Unscoped", reported.GetMessage(), StringComparison.Ordinal);
        Assert.NotEmpty(label);
    }
}
