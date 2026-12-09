using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelFreePermissionsTests
{
    private const string Members = """
        [RequirePermission("a")] [Get("a")] public Task A() => Task.CompletedTask;
        [RequirePermission("b")] [Get("b")] public Task B() => Task.CompletedTask;
        [RequirePermission("d")] [Get("d")] public Task D() => Task.CompletedTask;
        """;

    private static string Metadata(string key, string value) =>
        "[assembly: System.Reflection.AssemblyMetadata(\"" + key + "\", \"" + value + "\")]\n";

    private static string[] Refused(string metadata) =>
        [.. GateHost.Reported(GateHost.Run(Members, "", GateHost.Declarations + metadata), "APILITE019")
            .Select(d => d.GetMessage())];

    [Fact(DisplayName = "the permissions the neutral metadata key lists need no model id; the others are refused")]
    public void The_neutral_key_lists_the_exempt_permissions()
    {
        var refused = Refused(Metadata("Neemle.ApiLite.ModelFreePermissions.v1", "a\\nb\\nc"));

        var only = Assert.Single(refused);
        Assert.StartsWith("Action 'D' (route 'd') requires permission 'd'", only, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the key of the earlier name is no longer read: every permission is refused again")]
    public void The_old_key_is_not_read()
    {
        var refused = Refused(Metadata("Neemle.ApiLite.TenantFreePermissions.v1", "a\\nb\\nc"));

        Assert.Equal(3, refused.Length);
    }

    [Fact(DisplayName = "the key is read from the compilation and from the assemblies it references, once among them")]
    public void The_key_is_read_from_the_compilation()
    {
        var compilation = GateHost.Compile(Members, "", GateHost.Declarations
            + Metadata("Neemle.ApiLite.ModelFreePermissions.v1", "x\\ny\\nz"));

        Assert.Equal(["x", "y", "z"], ApiGenerator.ReadTenantFreePermissions(compilation).ToArray());
        Assert.Empty(ApiGenerator.ReadTenantFreePermissions(GateHost.Compile(Members, "", GateHost.Declarations
            + Metadata("Neemle.ApiLite.TenantFreePermissions.v1", "x\\ny\\nz"))));
        Assert.Empty(ApiGenerator.ReadTenantFreePermissions(GateHost.Compile(Members, "", GateHost.Declarations
            + Metadata("Neemle.ApiLite.ModelFreePermissions.v1", "x\\ny\\nz")
            + Metadata("Neemle.ApiLite.ModelFreePermissions.v1", "u"))));
    }
}
