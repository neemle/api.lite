using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (TL 803 round 1, D4, D10, D11, D12): what GeneratedText reads as a declaration, a call and a closing bracket.
[Trait("Layer", "Unit")]
public sealed class GeneratedTextDeclarationTests
{
    [Theory(DisplayName = "a generic method declaration has a body, whatever its generic list holds")]
    [InlineData("void M<T>() { Actual(); }")]
    [InlineData("void M<T, U>(int x) { Actual(); }")]
    [InlineData("static List<int> M<T, List<U>>(T a) { Actual(); }")]
    [InlineData("void M<T>([A(new int[] { 1 })] T x) { Actual(); }")]
    public void The_body_of_a_generic_method_is_found(string text) =>
        Assert.True(GeneratedText.Holds(GeneratedText.Method(text, "M", exact: true), "Actual();"));

    [Theory(DisplayName = "a call, a comparison and a text that never closes are not declarations")]
    [InlineData("M<int>(x);")]
    [InlineData("var y = M<int>(x) { };")]
    [InlineData("if (M < N) { Actual(); }")]
    [InlineData("void M<T(")]
    [InlineData("void M<T")]
    public void A_call_has_no_method_body(string text) =>
        Assert.Empty(GeneratedText.Method(text, "M", exact: true));

    [Theory(DisplayName = "a name followed by a parameter list and a body is a declaration, and by anything else is not")]
    [InlineData("void W(string n) { }", true)]
    [InlineData("void W(string n) => Do();", true)]
    [InlineData("void W<T>(T n) { }", true)]
    [InlineData("W(\"x\");", false)]
    [InlineData("w.W(\"x\");", false)]
    [InlineData("if (W(\"x\")) { }", false)]
    [InlineData("W", false)]
    public void A_declaration_is_told_from_a_call(string text, bool declaration)
    {
        var code = GeneratedText.Code(text);

        Assert.Equal(declaration, GeneratedText.IsDeclaration(code, code.FindIndex(t => t.Text == "W")));
    }

    [Theory(DisplayName = "closing generic brackets read as single tokens however they are written")]
    [InlineData("A<B<C>>", 7)]
    [InlineData("A<B<C> >", 7)]
    [InlineData("A<B<C<D>>>", 10)]
    [InlineData("A<B<C<D> > >", 10)]
    public void Closing_brackets_are_single_tokens(string text, int count) =>
        Assert.Equal(count, GeneratedText.Code(text).Count);
}
