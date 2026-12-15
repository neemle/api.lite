using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RemovedAuthorizerMemberTests
{
    private const string Id = "APILITE062";

    private const string Usings = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        """;

    private const string Two =
        " public Task<bool> HasPermissionAsync(string u, string p) => Task.FromResult(true); ";

    private const string Three =
        " public Task<bool> HasPermissionAsync(string u, string p, Guid? t) => Task.FromResult(true); ";

    private static readonly MetadataReference[] Shipped = GeneratorCompileHarness.PlatformReferences(
        path => Path.GetFileName(path).StartsWith("Neemle.ApiLite.", StringComparison.Ordinal)
            && Path.GetFileName(path) != "Neemle.ApiLite.Runtime.dll");

    private static readonly MetadataReference[] NoRuntime = GeneratorCompileHarness.PlatformReferences(
        path => Path.GetFileName(path).StartsWith("Neemle.ApiLite.", StringComparison.Ordinal));

    private static CSharpCompilation Library(
        string name, IEnumerable<string> sources, IEnumerable<MetadataReference> references)
    {
        var compilation = GeneratorCompileHarness.Compile(
            name, sources.Select(source => GeneratorCompileHarness.Parse(Usings + source)), references);
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return compilation;
    }

    private static Diagnostic[] Reported(CSharpCompilation compilation, BuildProperties? properties = null) =>
    [
        .. GeneratorCompileHarness.Run(compilation, properties ?? BuildProperties.None, new RegistrationGenerator())
            .Diagnostics.Where(d => d.Id == Id),
    ];

    private static Diagnostic[] Reported(string source, params MetadataReference[] also) =>
        Reported(Library("Authorizers", [source], [.. Shipped, .. also]));

    private static string Message(Diagnostic diagnostic) => diagnostic.GetMessage(CultureInfo.InvariantCulture);

    private static string Marked(string source, Diagnostic diagnostic) =>
        (Usings + source).Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length);

    private static MetadataReference Emitted(CSharpCompilation library, bool referenceOnly)
    {
        using var image = new MemoryStream();
        var emitted = library.Emit(
            image, options: new EmitOptions(metadataOnly: referenceOnly, includePrivateMembers: !referenceOnly));
        Assert.True(emitted.Success, string.Join(" | ", emitted.Diagnostics.Select(d => d.ToString())));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    [Theory(DisplayName = "[APIL-199] APILITE062 names a class, record or struct that implements IAuthorizer and also "
        + "has the removed public method")]
    [InlineData("public class A : IAuthorizer {" + Two + Three + "}", "A")]
    [InlineData("public record A : IAuthorizer {" + Two + Three + "}", "A")]
    [InlineData("public record struct A : IAuthorizer {" + Two + Three + "}", "A")]
    [InlineData("public struct A : IAuthorizer {" + Two + Three + "}", "A")]
    [InlineData("public class A : IAuthorizer { Task<bool> IAuthorizer.HasPermissionAsync(string u, string p) => "
        + "Task.FromResult(true);" + Three + "}", "A")]
    [InlineData("public class A : IAuthorizer {" + Two + "public Task<bool> HasPermissionAsync(string who, "
        + "string what, Guid? t = null) => Task.FromResult(true); }", "A")]
    [InlineData("public class B { public virtual Task<bool> HasPermissionAsync(string u, string p, Guid? t) => "
        + "Task.FromResult(true); } public class A : B, IAuthorizer {" + Two + "public override Task<bool> "
        + "HasPermissionAsync(string u, string p, Guid? t) => Task.FromResult(false); }", "A")]
    [InlineData("public class O { public class A : IAuthorizer {" + Two + Three + "} }", "O.A")]
    [InlineData("public abstract class A : IAuthorizer { public abstract Task<bool> HasPermissionAsync(string u, "
        + "string p);" + Three + "}", "A")]
    [InlineData("public class C {" + Three + "} public class B : C { } public class A : B, IAuthorizer {" + Two + "}",
        "A")]
    public void A_shape_with_the_removed_method_is_reported_once(string source, string named)
    {
        var diagnostic = Assert.Single(Reported(source));

        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.StartsWith($"'{named}' implements IAuthorizer", Message(diagnostic), StringComparison.Ordinal);
        Assert.Equal("HasPermissionAsync", Marked(source, diagnostic));
    }

    [Fact(DisplayName = "[APIL-199] APILITE062 says that ApiLite never calls the method and where its check goes")]
    public void The_message_is_the_reviewed_one()
    {
        var diagnostic = Assert.Single(Reported("public class A : IAuthorizer {" + Two + Three + "}"));

        Assert.Equal(
            "'A' implements IAuthorizer and also has a public HasPermissionAsync(string, string, Guid?). ApiLite asks "
            + "only HasPermissionAsync(userId, permission) and never calls this method itself. Move its check into "
            + "the two-argument method or into a Permission method of [assembly: ApiLiteModel], then remove or rename "
            + "it.",
            Message(diagnostic));
    }

    [Fact(DisplayName = "[APIL-199] APILITE062 reads a base class in source that does not implement IAuthorizer")]
    public void An_inherited_method_of_a_source_base_is_reported()
    {
        const string source = "public class B {" + Three + "} public class A : B, IAuthorizer {" + Two + "}";

        var diagnostic = Assert.Single(Reported(source));

        Assert.StartsWith("'A' implements", Message(diagnostic), StringComparison.Ordinal);
        Assert.Equal("HasPermissionAsync", Marked(source, diagnostic));
    }

    [Fact(DisplayName = "[APIL-199] APILITE062 reads a base class of an assembly that does not reference the runtime "
        + "and points at the type")]
    public void An_inherited_method_of_a_referenced_base_is_reported()
    {
        var older = Emitted(GeneratorCompileHarness.Compile("Older", """
            public class OldCheck
            {
                public System.Threading.Tasks.Task<bool> HasPermissionAsync(string u, string p, System.Guid? t) =>
                    System.Threading.Tasks.Task.FromResult(true);
            }
            """, NoRuntime), referenceOnly: false);
        const string source = "public class A : OldCheck, IAuthorizer {" + Two + "}";

        var diagnostic = Assert.Single(Reported(source, older));

        Assert.StartsWith("'A' implements", Message(diagnostic), StringComparison.Ordinal);
        Assert.Equal("A", Marked(source, diagnostic));
    }

    [Theory(DisplayName = "[APIL-199] APILITE062 names the internal and the nested authorizer of an assembly built "
        + "without the generator")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_referenced_assembly_is_scanned(bool referenceOnly)
    {
        var auth = Emitted(
            Library("Auth", [
                "internal class Hidden : IAuthorizer {" + Two + Three + "} "
                + "public class Outer { internal class Nested : IAuthorizer {" + Two + Three + "} }",
            ], Shipped),
            referenceOnly);

        var reported = Reported("public class Uses { }", auth);

        Assert.Equal(
            ["'Hidden' (assembly Auth)", "'Outer.Nested' (assembly Auth)"],
            reported.Select(d => Message(d).Split(" implements")[0]).Order(StringComparer.Ordinal));
        Assert.All(reported, d => Assert.Equal(Location.None, d.Location));
    }

    private const string Old = "public class OldCheck { public System.Threading.Tasks.Task<bool> HasPermissionAsync("
        + "string u, string p, System.Guid? t) => System.Threading.Tasks.Task.FromResult(true); }";

    private static MetadataReference Older(string source) => Emitted(
        GeneratorCompileHarness.Compile("Older", source, NoRuntime, uniqueName: false), referenceOnly: false);

    [Fact(DisplayName = "[SEC][APIL-199] D1 APILITE062 on an own class that inherits the method from a reference names "
        + "the assembly and a remedy that builds")]
    public void An_own_class_inheriting_the_method_from_a_reference()
    {
        const string source = "public class A : OldCheck, IAuthorizer {" + Two + "}";
        var older = Older(Old);

        var diagnostic = Assert.Single(Reported(source, older));

        Assert.EndsWith(
            "Its check lives in 'OldCheck' (assembly Older): fix assembly Older (remove or rename the method, "
            + "moving its check into the two-argument method or into a Permission method of "
            + "[assembly: ApiLiteModel] if it has one), or "
            + "implement IAuthorizer on a class that does not inherit it.", Message(diagnostic),
            StringComparison.Ordinal);
        Assert.DoesNotContain("Move its check", Message(diagnostic), StringComparison.Ordinal);
        Assert.Empty(Reported("public class A : IAuthorizer {" + Two + "}", older));
        Assert.Empty(Reported(source, Older("public class OldCheck { }")));
    }

    [Fact(DisplayName = "[SEC][APIL-199] D1 APILITE062 on the type of one reference that inherits the method from "
        + "another names the assembly of the method")]
    public void A_referenced_class_inheriting_the_method_from_another_reference()
    {
        var older = Older(Old);
        var leaf = Emitted(
            Library("Leaf", ["public class Leaf : OldCheck, IAuthorizer {" + Two + "}"], [.. Shipped, older]),
            referenceOnly: false);

        var diagnostic = Assert.Single(Reported("public class Uses { }", older, leaf));

        Assert.StartsWith("'Leaf' (assembly Leaf) implements", Message(diagnostic), StringComparison.Ordinal);
        Assert.EndsWith(
            "Its check lives in 'OldCheck' (assembly Older): fix assembly Older (remove or rename the method, "
            + "moving its check into the two-argument method or into a Permission method of "
            + "[assembly: ApiLiteModel] if it has one), or remove the reference to Leaf.", Message(diagnostic),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-199] APILITE062 on the type of a reference tells the host to fix that assembly or "
        + "remove the reference")]
    public void A_referenced_authorizer_is_told_the_library_remedy()
    {
        var auth = Emitted(
            Library("Auth", ["public class Old : IAuthorizer {" + Two + Three + "}"], Shipped), referenceOnly: false);

        var diagnostic = Assert.Single(Reported("public class Uses { }", auth));

        Assert.EndsWith(
            "then remove or rename it; fix that assembly or remove the reference.", Message(diagnostic),
            StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-199] a method that is not the removed public one, or a type that asks nothing of "
        + "IAuthorizer, is not reported")]
    [InlineData("public class A : IAuthorizer {" + Two
        + "private Task<bool> HasPermissionAsync(string u, string p, Guid? t) => Task.FromResult(true); }")]
    [InlineData("public class A : IAuthorizer {" + Two
        + "protected Task<bool> HasPermissionAsync(string u, string p, Guid? t) => Task.FromResult(true); }")]
    [InlineData("public class A : IAuthorizer {" + Two
        + "internal Task<bool> HasPermissionAsync(string u, string p, Guid? t) => Task.FromResult(true); }")]
    [InlineData("public class A : IAuthorizer {" + Two
        + "public static Task<bool> HasPermissionAsync(string u, string p, Guid? t) => Task.FromResult(true); }")]
    [InlineData("public class A : IAuthorizer {" + Two
        + "public Task<bool> HasPermissionAsync<T>(string u, string p, Guid? t) => Task.FromResult(true); }")]
    [InlineData("public class A : IAuthorizer {" + Two
        + "public Task<bool> HasPermissionAsync(string u, string p, Guid t) => Task.FromResult(true); }")]
    [InlineData("public class A : IAuthorizer {" + Two
        + "public Task<bool> HasPermissionAsync(string u, string p, int? t) => Task.FromResult(true); }")]
    [InlineData("public class A : IAuthorizer {" + Two
        + "public Task<bool> HasPermissionAsync(string u, string p, ref Guid? t) => Task.FromResult(true); }")]
    [InlineData("public class A : IAuthorizer {" + Two
        + "public Task<bool> HasPermissionAsync(string u, int p, Guid? t) => Task.FromResult(true); }")]
    [InlineData("public class A : IAuthorizer {" + Two
        + "public ValueTask<bool> HasPermissionAsync(string u, string p, Guid? t) => new(true); }")]
    [InlineData("public class A : IAuthorizer {" + Two
        + "public Task<int> HasPermissionAsync(string u, string p, Guid? t) => Task.FromResult(1); }")]
    [InlineData("public class A {" + Two + Three + "}")]
    [InlineData("public interface IOld : IAuthorizer {" + " Task<bool> HasPermissionAsync(string u, string p, "
        + "Guid? t); }")]
    public void Another_shape_is_not_reported(string source) => Assert.Empty(Reported(source));

    [Fact(DisplayName = "[APIL-199] APILITE062 is reported once for a partial authorizer in a library with no "
        + "controller and no MCP host, and not under the pre-compile stand-down")]
    public void A_library_with_no_controller_is_reported_once()
    {
        var library = Library(
            "Plain", ["public partial class A : IAuthorizer {" + Two + "}", "public partial class A {" + Three + "}"],
            Shipped);
        var stoodDown = new BuildProperties(
            new Dictionary<string, string>(StringComparer.Ordinal) { ["build_property.ApiLitePreCompile"] = "true" });

        Assert.Single(Reported(library));
        Assert.Empty(Reported(library, stoodDown));
    }
}
