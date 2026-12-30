using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-221: an [ApiParam] argument no generator can read is reported, never checked as "" and never left out. A
// generated constant reaches a generator as an error value, and a description of an unknown type takes every other
// argument of the declaration with it.
[Trait("Layer", "Unit")]
public sealed class ApiParamPeerArgumentsTests
{
    private const string Peer = """
        namespace Wire
        {
            public static class PeerTexts
            {
                public const string A = "a"; public const int N = 3;
                public const double D = 3; public const bool B = true;
            }
            public enum PeerKind { One }
            public static class PeerLimits { public const int Max = 3; }
        }
        """;

    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Wire
        {
            public sealed record Row(int A);
            public static class Own { public const string Text = PeerTexts.A; }
            /*types*/
            [ApiController]
            public sealed class Things
            {
                /*verb*/
                public Task<Outcome<Row>> Read(/*parameters*/) => throw new NotImplementedException();
            }
        }
        """;

    public static TheoryData<string, string> Parameters => new()
    {
        { "[ApiParam(\"k\", Values = new string[] { PeerTexts.A })] string kind", "Values" },
        { "[ApiParam(\"k\", Values = new string[] { \"b\", PeerTexts.A })] string kind", "Values" },
        { "[ApiParam(\"k\", MinLength = PeerTexts.N)] string kind", "MinLength" },
        { "[ApiParam(\"k\", MaxLength = PeerTexts.N)] string kind", "MaxLength" },
        { "[ApiParam(\"k\", Minimum = PeerTexts.N)] int kind", "Minimum" },
        { "[ApiParam(\"k\", Maximum = PeerTexts.D)] double kind", "Maximum" },
        { "[ApiParam(\"k\", Format = PeerTexts.A)] string kind", "Format" },
        { "[ApiParam(\"k\", Single = PeerTexts.B)] IReadOnlyList<string> kind", "Single" },
        { "[ApiParam(\"k\", ValuesFrom = typeof(PeerKind))] string kind", "ValuesFrom" },
        { "[ApiParam(\"k\", NumbersFrom = typeof(PeerLimits))] string kind", "NumbersFrom" },
        { "[ApiParam(\"k\", MaxLength = PeerTexts.N, MinLength = 1)] string kind", "MaxLength" },
        { "[ApiParam(Own.Text, MinLength = 1)] string kind", "Description" },
        { "[ApiParam(PeerTexts.A, MinLength = 1)] string kind", "an argument" },
        { "[ApiParam(PeerTexts.A)] string kind", "an argument" },
    };

    public static TheoryData<string, string> Members => new()
    {
        { "[property: ApiParam(\"t\", Values = new string[] { PeerTexts.A })] string Tag", "Values" },
        { "[property: OneOf(\"a\"), ApiParam(\"t\", Values = new string[] { PeerTexts.A })] string Tag", "Values" },
        { "[property: ApiParam(\"t\", MaxLength = PeerTexts.N)] string Tag", "MaxLength" },
        { "[property: MaxLength(5), ApiParam(\"t\", MaxLength = PeerTexts.N)] string Tag", "MaxLength" },
        { "[property: ApiParam(\"t\", Minimum = PeerTexts.N)] int Tag", "Minimum" },
        { "[property: ApiParam(\"t\", Format = PeerTexts.A)] string Tag", "Format" },
        { "[property: ApiParam(\"t\", ValuesFrom = typeof(PeerKind))] string Tag", "ValuesFrom" },
        { "[property: ApiParam(Own.Text)] string Tag", "Description" },
        { "[property: ApiParam(PeerTexts.A)] string Tag", "an argument" },
    };

    [Theory(DisplayName = "[APIL-221] an [ApiParam] argument of a parameter that cannot be read is APILITE012")]
    [MemberData(nameof(Parameters))]
    public void A_parameter_is_refused(string parameter, string argument)
    {
        var refusal = Refusal("", "[Get(\"x\")]", parameter);

        Assert.Equal("APILITE012", refusal.Id);
        Assert.Contains(": " + argument + " holds a value", refusal.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("another source generator", refusal.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-221] an [ApiParam] argument of a body member that cannot be read is APILITE069")]
    [MemberData(nameof(Members))]
    public void A_member_is_refused(string member, string argument)
    {
        var refusal = Refusal("public sealed record Put(" + member + ");", "[Post(\"x\")]", "Put put");

        Assert.Equal("APILITE069", refusal.Id);
        Assert.Contains("'Wire.Put.Tag'", refusal.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(": " + argument + " holds a value", refusal.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-221] a declaration that can be read is told what it was told before")]
    [InlineData("[ApiParam] string kind", "says nothing")]
    [InlineData("[ApiParam()] string kind", "says nothing")]
    [InlineData("[ApiParam(\"k\", Values = null!, Single = true)] string kind", "Single says")]
    public void A_readable_declaration_is_not_reported_as_unread(string parameter, string reason)
    {
        var refusal = Refusal("", "[Get(\"x\")]", parameter);

        Assert.Equal("APILITE012", refusal.Id);
        Assert.Contains(reason, refusal.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-221] a declaration of a referenced assembly has no syntax and is read as written")]
    public void A_referenced_declaration_is_read()
    {
        var references = GeneratorCompileHarness.ShippedReferences();
        var library = GeneratorCompileHarness.Compile(
            "Declared",
            "namespace Lib { public class C { public void M([Neemle.ApiLite.ApiParam(\"d\", MaxLength = 3)] "
            + "string a) { } } }",
            references);
        var image = new MemoryStream();
        Assert.True(library.Emit(image).Success);
        var host = GeneratorCompileHarness.Compile(
            "Host", "", [.. references, MetadataReference.CreateFromImage(image.ToArray())]);
        var method = host.GetTypeByMetadataName("Lib.C")!.GetMembers("M").OfType<IMethodSymbol>().Single();

        var declared = ApiParams.Read(method.Parameters[0])!;

        Assert.Null(declared.Unread);
        Assert.Equal(3, declared.MaxLength);
    }

    // Only a declaration in source is reported as unread, so only there may an argument be skipped: a referenced one
    // whose type the host cannot resolve keeps the constraint it was refused for.
    [Fact(DisplayName = "[APIL-221] a referenced declaration naming a type the host lacks keeps that argument")]
    public void A_referenced_declaration_keeps_a_type_the_host_lacks()
    {
        var references = GeneratorCompileHarness.ShippedReferences();
        var external = Image("Ext", "namespace Ext { public enum Kind { One } }", references);
        var library = Image(
            "Declared",
            "namespace Lib { public class C { public void M("
            + "[Neemle.ApiLite.ApiParam(\"d\", ValuesFrom = typeof(Ext.Kind))] string a) { } } }",
            [.. references, external]);
        var host = GeneratorCompileHarness.Compile("Host", "", [.. references, library]);
        var method = host.GetTypeByMetadataName("Lib.C")!.GetMembers("M").OfType<IMethodSymbol>().Single();

        var declared = ApiParams.Read(method.Parameters[0])!;

        Assert.Null(declared.Unread);
        Assert.True(declared.HasValueConstraint);
    }

    private static MetadataReference Image(string name, string source, IEnumerable<MetadataReference> references)
    {
        var image = new MemoryStream();
        Assert.True(GeneratorCompileHarness.Compile(name, source, references).Emit(image).Success);
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    private static Diagnostic Refusal(string types, string verb, string parameters)
    {
        var source = Source.Replace("/*types*/", types).Replace("/*verb*/", verb)
            .Replace("/*parameters*/", parameters);
        var compilation = GeneratorCompileHarness.Compile("PeerArguments", source, McpGoldenReferences.All());

        var outcome = GeneratorCompileHarness.Run(
            compilation, new ApiGenerator(), new OpenApiGenerator(), new ValidationGenerator(),
            new JsonCodecGenerator(), new SeenMembersGenerator(), new PeerTestDoubles.TextGenerator(Peer));

        Assert.All(outcome.Result.Results, x => Assert.Null(x.Exception));
        Assert.Empty(outcome.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return Assert.Single(outcome.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }
}
