using PhoneNumbers;

namespace PhoneDemo;

public static class PhoneRules
{
    private const string Region = "UA";
    private const int MaxLength = 64;

    public static bool IsPhone(string? value)
    {
        if (string.IsNullOrEmpty(value)) return true;
        if (value.Length > MaxLength) return false;

        var numbers = PhoneNumberUtil.GetInstance();
        try
        {
            return numbers.IsPossibleNumber(numbers.Parse(value, Region));
        }
        catch (NumberParseException)
        {
            return false;
        }
    }
}
