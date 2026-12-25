using PhoneNumbers;

namespace PhoneDemo;

public static class PhoneRules
{
    private const string Region = "UA";
    private const int MaxLength = 64;
    private const string Punctuation = " +-()./";

    public static bool IsPhone(string? value)
    {
        if (string.IsNullOrEmpty(value)) return true;
        if (value.Length > MaxLength || !LooksDialled(value)) return false;

        var numbers = PhoneNumberUtil.GetInstance();
        try
        {
            return numbers.IsValidNumber(numbers.Parse(value, Region));
        }
        catch (NumberParseException)
        {
            return false;
        }
    }

    private static bool LooksDialled(string value) =>
        (value[0] is '+' or '(' || char.IsAsciiDigit(value[0]))
        && value.All(symbol => char.IsAsciiDigit(symbol) || Punctuation.Contains(symbol));
}
