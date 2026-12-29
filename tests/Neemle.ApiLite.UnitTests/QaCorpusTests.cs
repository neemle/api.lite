using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-217 QA): inputs the goldens do not hold. It asserts nothing about the output: QaDump records it, and
// the workflow compares the records of the base generator with the records of the head generator.
public sealed class QaCorpusTests
{
    private const string Head = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Auth = Neemle.ApiLite.AuthorizeAttribute;
        using Who = Neemle.ApiLite.CurrentUserAttribute;
        using Fetch = Neemle.ApiLite.GetAttribute;
        using Tool = Neemle.ApiLite.McpToolAttribute;
        namespace Qa;
        public sealed record Body(string Text, int? Count);
        public enum Colour { Red, Green }

        """;

    public static TheoryData<string> Cases => new()
    {
        """
        [ApiController("erroneous")]
        public sealed class C
        {
            [McpTool("a.a", Mask = new[] { "x" }, EntryMask = 5, PublishedRefusals = "closed")]
            [Get("a")] public Task<IResult> A() => null!;
            [McpTool("a.b", PublishedRefusals = new object[] { 1, new[] { "q" } })]
            [Get("b")] public Task<IResult> B() => null!;
            [McpTool("a.c", Mask = null!, EntryMask = null!, PublishedRefusals = new string[] { null! })]
            [Get("c")] public Task<IResult> Cc() => null!;
            [McpTool] [Get("d")] public Task<IResult> D() => null!;
            [McpTool("a.e", Mask = Undefined.Value, PublishedRefusals = new[] { Undefined.Value })]
            [Get("e")] public Task<IResult> E() => null!;
            [McpTool("a.f", Mask = "m", Mask = new[] { "z" })] [Get("f")] public Task<IResult> F() => null!;
            [McpTool("a.g", PublishedRefusals = new[] { new[] { "n" } })]
            [Get("g")] public Task<IResult> G() => null!;
            [McpTool("a.h", PublishedRefusals = new string[2])] [Get("h")] public Task<IResult> H() => null!;
            [McpTool("a.i", PublishedRefusals = new string[] { })] [Get("i")] public Task<IResult> I() => null!;
            [McpTool("a.j", Mask = { "a" })] [Get("j")] public Task<IResult> J() => null!;
            [McpTool("a.k", EntryMask = new string[] { "a" }, Mask = typeof(int))]
            [Get("k")] public Task<IResult> K() => null!;
        }
        """,
        """
        [ApiController("docs/{id}")]
        public sealed class C
        {
            [Post("a")] public Task<IResult> A(string id, [ApiParam("b", MaxLength = 3)] Body body) => null!;
            [Get("b")] public Task<IResult> B(string id, [Who][ApiParam("u", ValuesFrom = typeof(Colour))] Guid user)
                => null!;
            [Get("c")] public Task<IResult> Cc(string id, [ApiParam("t", Values = new[] { "1" })] CancellationToken t,
                [ApiParam("h", NumbersFrom = typeof(List<>))] HttpContext h, [CurrentPat][ApiParam] string? pat)
                => null!;
            [Post("d")] public Task<IResult> D(string id, [ApiParam("x", ValuesFrom = typeof(Undefined))] Body one,
                [ApiParam("y", Values = null!, MinLength = -1)] Body two) => null!;
            [Get("e")] public Task<IResult> E([ApiParam("i", Minimum = double.NaN)] string id,
                [ApiParam("c", ValuesFrom = typeof(Colour), Single = true)] IReadOnlyList<string> c,
                [ApiParam] Colour colour) => null!;
        }
        """,
        """
        [ApiController("shapes")]
        public sealed class C
        {
            [Get("a")] public void A() { }
            [Get("b")] public string[] B() => null!;
            [Get("c")] public dynamic Cc() => null!;
            [Get("d")] public int D() => 0;
            [Get("e")] public Task<Outcome<Missing>> E() => null!;
            [Get("f")] public Outcome<Body> F() => null!;
            [Get("g")] public ValueTask<Outcome<Body>> G() => default;
            [Get("h")] public Task<T> H<T>(T value) => null!;
            [Get("i")] public ref int I() => throw null!;
            [Get("j")] public Missing J(Missing m) => null!;
            [Get("k")] public Task<Outcome<Body?>> K(ref int r, out string o, in long i, params string[] rest)
                => throw null!;
            [Post("l")] public Task<Outcome<int[]>> L(Body? body = null, int page = 3, Body? second = null) => null!;
        }
        """,
        """
        [ApiController("routes")]
        public sealed class C
        {
            [Get("{id}/{id}")] public Task<IResult> A(string id) => null!;
            [Get("{Id}/x/{id}")] public Task<IResult> B(string id) => null!;
            [Get("{a}{b}")] public Task<IResult> Cc(string a, string b) => null!;
            [Get("x/{}")] public Task<IResult> D() => null!;
            [Get("{id:int}")] public Task<IResult> E(int id) => null!;
            [Get("")] public Task<IResult> F() => null!;
            [Get(null!)] public Task<IResult> G() => null!;
            [Get("m")][Post("m")][Put("m")][Delete("m")] public Task<IResult> H(string? q) => null!;
            [Get] public Task<IResult> I() => null!;
            [Get(5)] public Task<IResult> J() => null!;
            [Get("{body}")] public Task<IResult> K(Body body) => null!;
            [Get("{who}/{token}")] public Task<IResult> L([Who] Guid who, CancellationToken token) => null!;
            [Fetch("alias")] public Task<IResult> M([Who] Guid who) => null!;
            [Get("lone/{missing}")] public Task<IResult> N(string @class) => null!;
        }
        """,
        """
        [Auth(Scheme = "classy")]
        public class Base { }
        [ApiController("inherited")]
        public sealed class Derived : Base
        {
            [Get("a")] public Task<IResult> A() => null!;
        }
        [ApiController("split")]
        public sealed partial class Split { [Get("a")] public Task<IResult> A() => null!; }
        [Auth(Scheme = "part")]
        public sealed partial class Split
        {
            [Authorize] [Get("b")] public Task<IResult> B() => null!;
            [Authorize(Scheme = "own")] [Get("c")] public Task<IResult> Cc() => null!;
            [RequirePermission("p")] [Get("d")] public Task<IResult> D() => null!;
            [RequirePermission(null!)] [Get("e")] public Task<IResult> E() => null!;
            [AuditPermissionDenial("t", "a", EntityIdRouteParameter = "id")] [Get("{id}")]
            public Task<IResult> F(string id) => null!;
            [Get("g")] public Task<IResult> G([Who][CurrentPat] string both) => null!;
        }
        """,
        """
        [ApiController("generic")]
        public sealed class C<T> { [Get("a")] public Task<Outcome<T>> A(T body) => null!; }
        public static class Outer
        {
            [ApiController("nested")]
            public sealed class Inner { [Tool("n.a", Mask = "m")] [Get("a")] public Task<Outcome<Body>> A() => null!; }
        }
        [McpToolHost]
        public sealed partial class Host
        {
            [Tool("h.a", Mask = "no", EntryMask = "  no entry ", PublishedRefusals = new[] { "c", "d" })]
            public Task<Outcome<Body>> A() => null!;
            [Tool("h.b", Mask = new[] { "x" }, PublishedRefusals = "q")]
            public Task<Outcome<Body>> B() => null!;
            [Tool("h.c", Mask = "no", PublishedRefusals = new string[0])]
            public Task<Outcome<Body>> Cc() => null!;
        }
        """,
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Record(string source)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "QaCorpus", Head + source, GeneratorCompileHarness.PlatformReferences());
        foreach (var generator in new Microsoft.CodeAnalysis.IIncrementalGenerator[]
                 {
                     new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(), new JsonCodecGenerator(),
                     new RegistrationGenerator(),
                 })
        {
            var run = Microsoft.CodeAnalysis.CSharp.CSharpGeneratorDriver
                .Create(generator)
                .RunGenerators(compilation)
                .GetRunResult();
            QaDump.Write(compilation, run, "corpus-");
            var result = Assert.Single(run.Results);
            Console.WriteLine(
                $"QACORPUS {generator.GetType().Name} sources={(result.Exception is null ? result.GeneratedSources.Length : -1)} "
                + $"diagnostics={result.Diagnostics.Length} exception={result.Exception?.GetType().Name}: "
                + result.Exception?.Message);
        }
    }
}
