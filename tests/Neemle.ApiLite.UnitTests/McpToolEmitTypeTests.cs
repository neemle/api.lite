using Neemle.ApiLite.Generator;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the reader that turns the display string of a type into the type the emitted code is
// written with: qualified names, generics and nesting, nullables, arrays of any rank, tuples with and without element
// names, and a string that is none of these, which is kept whole under the global namespace.
[Trait("Layer", "Unit")]
public sealed class McpToolEmitTypeTests
{
    private static string Spell(CsType type) =>
        GeneratorCompileHarness.Flat(Cs.Document().Class("T").Field(type, "F").Public().End().End().Render())
            .Split('{')[1].Replace("}", "").Trim();

    [Theory(DisplayName = "a display string is read as the type it spells")]
    [InlineData("System.String", "global::System.String")]
    [InlineData(" A", "global::A")]
    [InlineData("A.@class", "global::A.@class")]
    [InlineData("Outer.Inner<A, B>.Nested<C>", "global::Outer.Inner<A, B>.Nested<C>")]
    [InlineData("A<B>.C", "global::A<B>.C")]
    [InlineData("A<B>.C<D>.E", "global::A<B>.C<D>.E")]
    [InlineData("A.B<C<D>, E>", "global::A.B<C<D>, E>")]
    [InlineData("X?", "global::X?")]
    [InlineData("X??", "global::X?")]
    [InlineData("X[,]", "global::X[,]")]
    [InlineData("X?[]", "global::X?[]")]
    [InlineData("(int A, string B)", "(int A, string B)")]
    [InlineData("(int, (string, long))", "(int, (string, long))")]
    [InlineData("(int, string)[]", "(int, string)[]")]
    [InlineData("A<B>.C?", "global::A<B>.C?")]
    [InlineData("A<B>.C[]", "global::A<B>.C[]")]
    [InlineData("A[x]", "global::A[]")]
    public void A_display_string_is_read(string display, string spelt) =>
        Assert.Equal($"public {spelt} F;", Spell(McpToolEmit.TypeOf(display)));

    [Theory(DisplayName = "a list that is not closed is closed where the string ends")]
    [InlineData("(int, string", "(int, string)")]
    [InlineData("A<B", "global::A<B>")]
    [InlineData("A<B, C", "global::A<B, C>")]
    public void An_unclosed_list_ends_with_the_string(string display, string spelt) =>
        Assert.Equal($"public {spelt} F;", Spell(McpToolEmit.TypeOf(display)));

    [Theory(DisplayName = "a string that does not end where the reading ends is one name, kept whole")]
    [InlineData("A.B C")]
    [InlineData("A:B")]
    [InlineData("A.1")]
    [InlineData("A.")]
    [InlineData("A[")]
    [InlineData("A[,")]
    [InlineData("(int !")]
    [InlineData("A<B!")]
    [InlineData("")]
    public void A_string_that_is_no_type_is_kept_whole(string display) =>
        Assert.Equal("global::" + display, McpToolEmit.TypeOf(display).Name);
}
