using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the shapes ApiGenerator's readers take decisions on that a controller written with
// the shipped attributes never shows: an attribute declared with fewer constructor arguments than the shipped one (a
// lookalike in source, which the generator reads by name), an argument that is not a string, a return type that is no
// Task of an outcome, a parameter that is no named type. Each test names the arm it pins; the arm swapped, the
// assertion fails.
[Trait("Layer", "Unit")]
public sealed class ApiGeneratorShapeTests
{
    // The attributes the generator reads by name, each with the constructors a lookalike may declare.
    private const string Lookalikes = """
        using System;
        using System.Threading.Tasks;
        namespace Neemle.ApiLite
        {
            public sealed class ApiControllerAttribute : Attribute
            {
                public ApiControllerAttribute() { }
                public ApiControllerAttribute(object prefix) { }
                public object? Versioned { get; set; }
                public object? SkipTenantResolution { get; set; }
            }
            public sealed class ApiRoutePrefixAttribute : Attribute
            {
                public ApiRoutePrefixAttribute() { }
                public ApiRoutePrefixAttribute(object prefix) { }
            }
            public sealed class GetAttribute : Attribute { public GetAttribute(string route) { } }
            public sealed class RequirePermissionAttribute : Attribute
            {
                public RequirePermissionAttribute() { }
                public RequirePermissionAttribute(string permission) { }
            }
            public sealed class AuditPermissionDenialAttribute : Attribute
            {
                public AuditPermissionDenialAttribute() { }
                public AuditPermissionDenialAttribute(object entity) { }
                public AuditPermissionDenialAttribute(string entity, object attempted) { }
                public string? EntityIdRouteParameter { get; set; }
                public string? Other { get; set; }
            }
        }

        """;

    private static CSharpCompilation Compile(string source, string? name = null) =>
        GeneratorCompileHarness.Compile(
            name ?? "Shape_" + Guid.NewGuid().ToString("N"), Lookalikes + source,
            GeneratorCompileHarness.PlatformReferences(), uniqueName: false);

    private static INamedTypeSymbol Type(CSharpCompilation compilation, string name) =>
        compilation.GetTypeByMetadataName(name) ?? throw new InvalidOperationException(name);

    private static ApiGenerator.Controller Read(string source, string name = "S.C") =>
        ApiGenerator.ReadController(Type(Compile(source), name));

    [Theory(DisplayName = "the assembly token is the name's letters and digits, the first one capitalized, App when "
                          + "there are none and a leading underscore before a digit")]
    [InlineData("ab-cd", "Abcd")]
    [InlineData("1ab", "_1ab")]
    [InlineData("--", "App")]
    public void The_assembly_token_is_a_type_name(string assembly, string expected)
    {
        Assert.Equal(expected, ApiGenerator.AsmToken(Compile("", assembly)));
    }

    [Fact(DisplayName = "an assembly with no name has the token App")]
    public void An_unnamed_assembly_is_App()
    {
        var compilation = CSharpCompilation.Create(null, [], GeneratorCompileHarness.PlatformReferences());

        Assert.Equal("App", ApiGenerator.AsmToken(compilation));
    }

    private static string[] TenantFree(params string?[] carriers)
    {
        var lines = carriers.Select(c => c is null
            ? "[assembly: System.Reflection.AssemblyMetadata(\"Neemle.ApiLite.TenantFreePermissions.v1\", null)]"
            : $"[assembly: System.Reflection.AssemblyMetadata(\"Neemle.ApiLite.TenantFreePermissions.v1\", \"{c}\")]");
        return [.. ApiGenerator.ReadTenantFreePermissions(Compile("", "TenantFree").AddSyntaxTrees(
            GeneratorCompileHarness.Parse(string.Join("\n", lines))))];
    }

    [Fact(DisplayName = "a tenant-free list is read from exactly one carrier of a non-empty value")]
    public void A_tenant_free_list_has_one_non_empty_carrier()
    {
        Assert.Equal(["a", "b"], TenantFree("a\\nb"));
        Assert.Empty(TenantFree());
        Assert.Empty(TenantFree("a", "b"));
        Assert.Empty(TenantFree((string?)null));
        Assert.Empty(TenantFree(""));
    }

    [Fact(DisplayName = "a tenant-free list with a blank, padded or repeated name is ignored as a whole")]
    public void A_malformed_tenant_free_list_is_ignored()
    {
        Assert.Empty(TenantFree("a\\n\\nb"));
        Assert.Empty(TenantFree("a\\n b"));
        Assert.Empty(TenantFree("a\\na"));
    }

    [Fact(DisplayName = "an [ApiController] with no constructor argument, or one that is no string, has no prefix and "
                        + "no opt-in")]
    public void A_controller_attribute_without_a_string_prefix_does_not_opt_in()
    {
        var compilation = Compile("""
            namespace S
            {
                using L = Neemle.ApiLite;
                [L.ApiController] public sealed class Bare { }
                [L.ApiController(5)] public sealed class Number { }
                [L.ApiController("v")] public sealed class Prefixed { }
                [L.ApiController(Versioned = true)] public sealed class Versioned { }
                [L.ApiController(Versioned = false)] public sealed class Unversioned { }
                [L.ApiController(Versioned = "yes")] public sealed class Worded { }
                public sealed class Plain { }
            }
            """);

        Assert.Equal((false, "", ""), ApiGenerator.ReadRoutePrefix(Type(compilation, "S.Bare")));
        Assert.Equal((false, "", ""), ApiGenerator.ReadRoutePrefix(Type(compilation, "S.Number")));
        Assert.Equal((false, "", ""), ApiGenerator.ReadRoutePrefix(Type(compilation, "S.Unversioned")));
        Assert.Equal((false, "", ""), ApiGenerator.ReadRoutePrefix(Type(compilation, "S.Worded")));
        Assert.Equal((false, "", ""), ApiGenerator.ReadRoutePrefix(Type(compilation, "S.Plain")));
        Assert.True(ApiGenerator.ReadRoutePrefix(Type(compilation, "S.Versioned")).OptIn);
        Assert.False(ApiGenerator.HasSkipTenantResolution(Type(compilation, "S.Versioned")));
        Assert.Equal("v", ApiGenerator.ReadRoutePrefix(Type(compilation, "S.Prefixed")).CtrlPrefix);
    }

    [Fact(DisplayName = "the assembly's route prefix is the default for a prefix that is missing or is no string, and "
                        + "the written one otherwise; a class with no [ApiController] skips no tenant resolution")]
    public void The_global_prefix_falls_back_to_the_default()
    {
        string Global(string assemblyAttribute) => ApiGenerator.ReadRoutePrefix(Type(
            Compile("[Neemle.ApiLite.ApiController(\"v\")] public sealed class C { }")
                .AddSyntaxTrees(GeneratorCompileHarness.Parse(assemblyAttribute)), "C")).GlobalPrefix;

        Assert.Equal(ApiRoutePrefixDefault.Value, Global(""));
        Assert.Equal(ApiRoutePrefixDefault.Value, Global("[assembly: Neemle.ApiLite.ApiRoutePrefix]"));
        Assert.Equal(ApiRoutePrefixDefault.Value, Global("[assembly: Neemle.ApiLite.ApiRoutePrefix(5)]"));
        Assert.Equal("edge", Global("[assembly: Neemle.ApiLite.ApiRoutePrefix(\"edge\")]"));
        Assert.False(ApiGenerator.HasSkipTenantResolution(Type(Compile("public sealed class Plain { }"), "Plain")));
    }

    [Fact(DisplayName = "SkipTenantResolution is read only when it is the boolean true")]
    public void Skipping_is_a_true_boolean()
    {
        var compilation = Compile("""
            [Neemle.ApiLite.ApiController(SkipTenantResolution = "yes")] public sealed class Text { }
            [Neemle.ApiLite.ApiController(SkipTenantResolution = false)] public sealed class No { }
            [Neemle.ApiLite.ApiController(SkipTenantResolution = true)] public sealed class Yes { }
            """);

        Assert.False(ApiGenerator.HasSkipTenantResolution(Type(compilation, "Text")));
        Assert.False(ApiGenerator.HasSkipTenantResolution(Type(compilation, "No")));
        Assert.True(ApiGenerator.HasSkipTenantResolution(Type(compilation, "Yes")));
        Assert.False(ApiGenerator.ReadRoutePrefix(Type(compilation, "Yes")).OptIn);
    }

    [Fact(DisplayName = "a permission-denial audit keeps the arguments it was given and nothing it was not")]
    public void An_audit_carries_only_what_is_declared()
    {
        var controller = Read("""
            namespace S
            {
                using L = Neemle.ApiLite;
                public sealed class C
                {
                    public C() { }
                    [L.Get("a")] [L.AuditPermissionDenial] public Task A() => Task.CompletedTask;
                    [L.Get("b")] [L.AuditPermissionDenial("e")] public Task B() => Task.CompletedTask;
                    [L.Get("c")] [L.AuditPermissionDenial(5)] public Task C2() => Task.CompletedTask;
                    [L.Get("d")] [L.AuditPermissionDenial("e", 7)] public Task D() => Task.CompletedTask;
                    [L.Get("e")] [L.AuditPermissionDenial("e", "t", Other = "x")]
                    public Task E() => Task.CompletedTask;
                    [L.Get("f")]
                    [L.AuditPermissionDenial("e", "t", EntityIdRouteParameter = "id", Other = "x")]
                    public Task F() => Task.CompletedTask;
                }
            }
            """);

        ApiGenerator.PermissionDenialAuditDeclaration Audit(string action) =>
            Assert.Single(controller.Actions.Single(a => a.Name == action).PermissionDenialAudits);

        Assert.Equal(new ApiGenerator.PermissionDenialAuditDeclaration(null, null, null), Audit("A"));
        Assert.Equal(new ApiGenerator.PermissionDenialAuditDeclaration("e", null, null), Audit("B"));
        Assert.Equal(new ApiGenerator.PermissionDenialAuditDeclaration(null, null, null), Audit("C2"));
        Assert.Equal(new ApiGenerator.PermissionDenialAuditDeclaration("e", null, null), Audit("D"));
        Assert.Equal(new ApiGenerator.PermissionDenialAuditDeclaration("e", "t", null), Audit("E"));
        Assert.Equal(new ApiGenerator.PermissionDenialAuditDeclaration("e", "t", "id"), Audit("F"));
    }

    [Fact(DisplayName = "a [RequirePermission] with no argument still asks, for the empty permission")]
    public void A_permission_without_an_argument_is_empty()
    {
        var controller = Read("""
            namespace S
            {
                using L = Neemle.ApiLite;
                public sealed class C
                {
                    public C() { }
                    [L.Get("a")] [L.RequirePermission] public Task A() => Task.CompletedTask;
                    [L.Get("b")] [L.RequirePermission("p")] public Task B() => Task.CompletedTask;
                }
            }
            """);

        Assert.Equal("", controller.Actions.Single(a => a.Name == "A").Permission);
        Assert.Equal("p", controller.Actions.Single(a => a.Name == "B").Permission);
    }

    [Fact(DisplayName = "a route that is only separators combines to the root")]
    public void An_empty_route_is_the_root()
    {
        Assert.Equal("/", ApiGenerator.CombineRoute("", "/", ""));
        Assert.Equal("/a/b", ApiGenerator.CombineRoute("/a/", "", "b"));
    }

    private const string Outcomes = """
        namespace S
        {
            public sealed class Ok<T> { public int OkStatusCode => 201; }
            public sealed class Static<T> { public static int OkStatusCode => 201; }
            public sealed class Hidden<T> { internal int OkStatusCode => 201; }
            public sealed class Text<T> { public string OkStatusCode => "201"; }
            public sealed class Pair<T, U> { }
            public sealed class Shapes
            {
                public int[] Array() => null!;
                public void Void() { }
                public Task Plain() => Task.CompletedTask;
                public System.Collections.Generic.Dictionary<int, int> TwoArguments() => null!;
                public System.Collections.Generic.List<int> NotATask() => null!;
                public Task<int> NotGeneric() => null!;
                public Task<System.Collections.Generic.Dictionary<int, int>> InnerTwoArguments() => null!;
                public Task<Pair<int, int>> InnerPair() => null!;
                public Task<int[]> InnerArray() => null!;
                public Task<Ok<int>> WithStatus() => null!;
                public Task<Static<int>> Static() => null!;
                public Task<Hidden<int>> Hidden() => null!;
                public Task<Text<int>> Text() => null!;
                public Task<Ok<System.Collections.Generic.List<string>>> OfList() => null!;
            }
        }
        """;

    private static ITypeSymbol Returned(string method) =>
        Type(Compile(Outcomes), "S.Shapes").GetMembers(method).OfType<IMethodSymbol>().Single().ReturnType;

    [Theory(DisplayName = "only a Task of a one-argument generic is an outcome: any other return type has no carrier, "
                          + "no OK type and no status")]
    [InlineData("Array")]
    [InlineData("Void")]
    [InlineData("Plain")]
    [InlineData("TwoArguments")]
    [InlineData("NotATask")]
    [InlineData("NotGeneric")]
    [InlineData("InnerTwoArguments")]
    [InlineData("InnerPair")]
    [InlineData("InnerArray")]
    public void A_return_type_that_is_no_outcome_has_no_shape(string method)
    {
        var returned = Returned(method);

        Assert.Null(ApiGenerator.OutcomeCarrier(returned));
        Assert.Null(ApiGenerator.OutcomeOkTypeName(returned));
        Assert.False(ApiGenerator.OutcomeCarriesOkStatus(returned));
    }

    [Theory(DisplayName = "an outcome states an OK status only through a public instance int property OkStatusCode")]
    [InlineData("WithStatus", true)]
    [InlineData("Static", false)]
    [InlineData("Hidden", false)]
    [InlineData("Text", false)]
    public void The_status_property_is_a_public_instance_int(string method, bool carries)
    {
        var returned = Returned(method);

        Assert.NotNull(ApiGenerator.OutcomeCarrier(returned));
        Assert.Equal(carries, ApiGenerator.OutcomeCarriesOkStatus(returned));
    }

    [Fact(DisplayName = "the OK type of an outcome of a list is named List and its element")]
    public void An_outcome_of_a_list_is_named_by_its_element()
    {
        Assert.Equal("ListString", ApiGenerator.OutcomeOkTypeName(Returned("OfList")));
    }

    [Fact(DisplayName = "an action with no route tokens recorded resolves to itself; one with empty token names has no "
                        + "token even when the route carries one")]
    public void Resolving_needs_recorded_tokens_and_named_ones()
    {
        var recorded = Read("""
            namespace S
            {
                using L = Neemle.ApiLite;
                public sealed class C
                {
                    public C() { }
                    [L.Get("x/{tenantId}/{scopeId}")] public Task A() => Task.CompletedTask;
                }
            }
            """).Actions.Single();
        var bare = new ApiGenerator.Action("Get", "x", "x", false, "A", false, null, default, default, false, false);

        Assert.Same(bare, bare.Resolve(ApiLiteBindings.Default));
        var both = recorded.Resolve(ApiLiteBindings.Default);
        Assert.True(both.HasTenantToken && both.HasScopeToken);
        var none = recorded.Resolve(new ApiLiteBindings { TenantRouteToken = "", ScopeRouteToken = "" });
        Assert.False(none.HasTenantToken || none.HasScopeToken);
        var scopeOnly = recorded.Resolve(new ApiLiteBindings { TenantRouteToken = "" });
        Assert.True(!scopeOnly.HasTenantToken && scopeOnly.HasScopeToken);
    }
}
