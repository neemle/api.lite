using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class NumericFieldLexemeTests
{
    private const long Max = NumericFieldLexeme.MaxSafeInteger;

    private static NumericFieldLexeme Lex(string token) => NumericFieldLexeme.FromToken(token.AsSpan());

    [Fact]
    public void The_safe_integer_text_is_the_invariant_rendering_of_the_single_bound()
    {
        Assert.Equal("9007199254740991", NumericFieldLexeme.MaxSafeIntegerText);
    }


    [Fact]
    public void The_single_bound_is_the_largest_exactly_representable_integer()
    {
        Assert.Equal(9007199254740991L, NumericFieldLexeme.MaxSafeInteger);
        Assert.Equal((1L << 53) - 1, NumericFieldLexeme.MaxSafeInteger);
    }


    [Theory]
    [InlineData("1999")]
    [InlineData("1.999e3")]
    [InlineData("1999.0")]
    [InlineData("19.99e2")]
    [InlineData("1999e0")]
    [InlineData("0.1999e4")]
    [InlineData("19990e-1")]
    [InlineData("1999.000E+0")]
    public void Equivalent_spellings_of_the_same_integer_are_integral_within_the_bound(string token)
    {
        var lexeme = Lex(token);

        Assert.True(lexeme.IsWellFormed);
        Assert.True(lexeme.IsIntegralWithin(Max, allowNegative: true));
    }


    [Theory]
    [InlineData("1999", 1999)]
    [InlineData("1.999e3", 1999)]
    [InlineData("1999.0", 1999)]
    [InlineData("19.99e2", 1999)]
    [InlineData("100", 100)]
    [InlineData("1e2", 100)]
    public void Equivalent_spellings_agree_on_the_exact_value_at_a_tight_bound(string token, long value)
    {
        var lexeme = Lex(token);

        Assert.True(lexeme.IsIntegralWithin(value, allowNegative: false));
        Assert.False(lexeme.IsIntegralWithin(value - 1, allowNegative: false));
    }


    [Theory]
    [InlineData("9007199254740991", true)]
    [InlineData("9007199254740992", false)]
    [InlineData("9007199254740993", false)]
    [InlineData("9.007199254740991e15", true)]
    [InlineData("9007199254740991.0", true)]
    [InlineData("90071992547409910e-1", true)]
    [InlineData("900719925474099.2e1", false)]
    [InlineData("9007199254740991.0000000000000000000001", false)]
    [InlineData("1e15", true)]
    [InlineData("9e15", true)]
    [InlineData("9.1e15", false)]
    [InlineData("1e16", false)]
    [InlineData("1e19", false)]
    [InlineData("12345678901234567890", false)]
    [InlineData("1e400", false)]
    public void The_safe_integer_boundary_is_decided_on_the_exact_value_not_on_a_rounded_double(string token, bool expected)
    {
        Assert.Equal(expected, Lex(token).IsIntegralWithin(Max, allowNegative: true));
        Assert.Equal(expected, Lex("-" + token).IsIntegralWithin(Max, allowNegative: true));
    }


    [Theory]
    [InlineData("0")]
    [InlineData("0.0")]
    [InlineData("0.000")]
    [InlineData("0e999999")]
    [InlineData("0.0e-999999")]
    public void Zero_in_any_spelling_is_integral_for_every_kind(string token)
    {
        Assert.True(Lex(token).IsIntegralWithin(Max, allowNegative: false));
        Assert.True(Lex(token).IsIntegralWithin(Max, allowNegative: true));
    }


    [Theory]
    [InlineData("1e-400")]
    [InlineData("-1e-400")]
    [InlineData("0.9999999999999999999999")]
    [InlineData("1999.5")]
    [InlineData("0.5")]
    [InlineData("1999.0000000000000000000001")]
    [InlineData("1e-1")]
    [InlineData("19.99")]
    public void A_fractional_or_underflowing_value_is_never_integral_even_when_a_double_would_collapse_it(string token)
    {
        Assert.False(Lex(token).IsIntegralWithin(Max, allowNegative: true));
    }


    [Theory]
    [InlineData("-1999", true, true)]
    [InlineData("-1999", false, false)]
    [InlineData("-1", false, false)]
    [InlineData("-1e0", false, false)]
    [InlineData("-9007199254740991", true, true)]
    [InlineData("-9007199254740992", true, false)]
    [InlineData("1999", false, true)]
    public void Sign_is_refused_unless_the_kind_allows_it(string token, bool allowNegative, bool expected)
    {
        Assert.Equal(expected, Lex(token).IsIntegralWithin(Max, allowNegative));
    }


    [Theory]
    [InlineData("100", 100, true)]
    [InlineData("101", 100, false)]
    [InlineData("3600", 3600, true)]
    [InlineData("3601", 3600, false)]
    [InlineData("0", 0, true)]
    [InlineData("1", 0, false)]
    public void An_arbitrary_bound_up_to_the_safe_maximum_is_honoured(string token, long max, bool expected)
    {
        Assert.Equal(expected, Lex(token).IsIntegralWithin(max, allowNegative: false));
    }


    [Theory]
    [InlineData(-1L)]
    [InlineData(Max + 1)]
    public void A_bound_outside_zero_to_the_safe_maximum_is_a_programming_error(long max)
    {
        var lexeme = Lex("1");

        Assert.Throws<ArgumentOutOfRangeException>(() => lexeme.IsIntegralWithin(max, allowNegative: true));
    }


    [Theory]
    [InlineData("0")]
    [InlineData("0.0")]
    [InlineData("100")]
    [InlineData("100.0")]
    [InlineData("100.000000000000")]
    [InlineData("1e2")]
    [InlineData("1.00e2")]
    [InlineData("12.5")]
    [InlineData("1.25e1")]
    [InlineData("125e-1")]
    [InlineData("99.99999999999999")]
    [InlineData("33.333333333333336")]
    [InlineData("0.1")]
    [InlineData("1e-300")]
    [InlineData("0e-999999")]
    public void Percent_accepts_a_finite_value_from_zero_to_one_hundred_inclusive(string token)
    {
        Assert.True(Lex(token).IsPercentInRange());
    }


    [Theory]
    [InlineData("100.01")]
    [InlineData("100.0000000001")]
    [InlineData("101")]
    [InlineData("1000")]
    [InlineData("1e3")]
    [InlineData("1.001e2")]
    [InlineData("-0.1")]
    [InlineData("-1")]
    [InlineData("-1e-400")]
    [InlineData("1e400")]
    [InlineData("1e-400")]
    [InlineData("1e-301")]
    [InlineData("100.000000000000000001")]
    [InlineData("12.345678901234567891")]
    public void Percent_refuses_out_of_range_underflowing_and_over_precise_values(string token)
    {
        Assert.False(Lex(token).IsPercentInRange());
    }


    [Theory]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("+1")]
    [InlineData("01")]
    [InlineData("-01")]
    [InlineData("1.")]
    [InlineData(".5")]
    [InlineData("1e")]
    [InlineData("1e+")]
    [InlineData("1e-")]
    [InlineData("1.e5")]
    [InlineData("1.5.2")]
    [InlineData("1e5e5")]
    [InlineData("0x10")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("\"1\"")]
    [InlineData("1_000")]
    [InlineData("١٢٣")]
    public void A_token_outside_the_json_number_grammar_is_not_well_formed_and_answers_no_query(string token)
    {
        var lexeme = Lex(token);

        Assert.False(lexeme.IsWellFormed);
        Assert.False(lexeme.IsOverlong);
        Assert.False(lexeme.IsIntegralWithin(Max, allowNegative: true));
        Assert.False(lexeme.IsPercentInRange());
    }


    [Fact]
    public void The_default_lexeme_is_not_well_formed()
    {
        var lexeme = default(NumericFieldLexeme);

        Assert.False(lexeme.IsWellFormed);
        Assert.False(lexeme.IsIntegralWithin(Max, allowNegative: true));
        Assert.False(lexeme.IsPercentInRange());
    }


    [Fact]
    public void A_token_over_the_length_cap_is_overlong_and_refused_by_every_query()
    {
        var token = "1e" + new string('9', 10_000);
        var lexeme = Lex(token);

        Assert.True(lexeme.IsOverlong);
        Assert.False(lexeme.IsIntegralWithin(Max, allowNegative: true));
        Assert.False(lexeme.IsPercentInRange());
    }


    [Fact]
    public void A_zero_padded_token_just_over_the_cap_is_overlong_even_though_its_value_is_small()
    {
        var token = "0." + new string('0', NumericFieldLexeme.MaxTokenLength) + "1";
        var lexeme = Lex(token);

        Assert.True(lexeme.IsOverlong);
        Assert.False(lexeme.IsPercentInRange());
    }


    [Fact]
    public void A_token_exactly_at_the_cap_is_still_parsed()
    {
        var token = "1" + new string('0', NumericFieldLexeme.MaxTokenLength - 1);
        var lexeme = Lex(token);

        Assert.Equal(NumericFieldLexeme.MaxTokenLength, token.Length);
        Assert.False(lexeme.IsOverlong);
        Assert.True(lexeme.IsWellFormed);
        Assert.False(lexeme.IsIntegralWithin(Max, allowNegative: true));
        Assert.False(lexeme.IsPercentInRange());
    }


    [Theory]
    [InlineData("1e99999999999999999999999")]
    [InlineData("1e-99999999999999999999")]
    [InlineData("-1e99999999999999999999999")]
    [InlineData("0.00000000000000000000000000000000001e99999999999999999999999")]
    public void A_hostile_exponent_inside_the_cap_is_refused_without_being_expanded(string token)
    {
        var lexeme = Lex(token);

        Assert.True(lexeme.IsWellFormed);
        Assert.False(lexeme.IsIntegralWithin(Max, allowNegative: true));
        Assert.False(lexeme.IsPercentInRange());
    }


    [Fact]
    public void Work_does_not_grow_with_the_exponent()
    {
        const string small = "1e5";
        var huge = "1e" + new string('9', 200);

        for (var warm = 0; warm < 3; warm++)
        {
            Lex(small).IsIntegralWithin(Max, allowNegative: true);
            Lex(huge).IsIntegralWithin(Max, allowNegative: true);
            Lex(huge).IsPercentInRange();
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            var lexeme = Lex(huge);
            Assert.False(lexeme.IsIntegralWithin(Max, allowNegative: true));
            Assert.False(lexeme.IsPercentInRange());
            Assert.True(Lex(small).IsIntegralWithin(Max, allowNegative: true));
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 4096, $"allocated {allocated} bytes across 100 hostile-exponent parses");
    }


    [Fact]
    public void A_ten_thousand_digit_exponent_is_refused_in_bounded_work()
    {
        var token = "1e" + new string('7', 10_000);
        var lexeme = Lex(token);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var integral = lexeme.IsIntegralWithin(Max, allowNegative: true);
        var percent = lexeme.IsPercentInRange();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.False(integral);
        Assert.False(percent);
        Assert.True(allocated < 1024, $"queries allocated {allocated} bytes");
    }


    [Fact]
    public void The_utf8_and_text_entry_points_decide_identically()
    {
        string[] tokens =
        [
            "1999", "1.999e3", "19.99e2", "9007199254740991", "9007199254740992", "-1", "0", "100", "100.01", "12.5",
            "1e-400", "1e400", "01", "1.", "", "abc", "1e" + new string('9', 400), "-9007199254740991", "1e-300"
        ];

        foreach (var token in tokens)
        {
            var fromText = NumericFieldLexeme.FromToken(token.AsSpan());
            var fromBytes = NumericFieldLexeme.FromToken(Encoding.UTF8.GetBytes(token));

            Assert.Equal(fromText.IsWellFormed, fromBytes.IsWellFormed);
            Assert.Equal(fromText.IsOverlong, fromBytes.IsOverlong);
            Assert.Equal(fromText.IsIntegralWithin(Max, true), fromBytes.IsIntegralWithin(Max, true));
            Assert.Equal(fromText.IsIntegralWithin(Max, false), fromBytes.IsIntegralWithin(Max, false));
            Assert.Equal(fromText.IsPercentInRange(), fromBytes.IsPercentInRange());
        }
    }

}
