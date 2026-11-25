namespace Neemle.Api.Lite;

public static class McpEmptyString
{
    public const string Clear =
        "For an argument whose hint says CLEAR, an empty string clears it, and omitting it or sending null leaves it UNCHANGED.";

    public const string OptionalId =
        "For an optional id, number or date that is not clearable, an empty string is the same as omitting it.";

    public const string RequiredId = "A required id sent as an empty string is refused.";

    public const string SetBlankTail = "omit the argument instead of passing an empty value.";

    public const string SetBlank = "A set argument sent empty or blank is refused; " + SetBlankTail;

    public const string FreeForm =
        "Free text keeps an empty string as sent, unless the argument's own hint says it is refused, ignored or cleared.";

    public const string Rule = Clear + " " + OptionalId + " " + RequiredId + " " + SetBlank + " " + FreeForm;
}
