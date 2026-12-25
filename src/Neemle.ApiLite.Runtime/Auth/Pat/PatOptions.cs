namespace Neemle.ApiLite;

public sealed class PatOptions
{
    public string Name
    {
        get;
        init
        {
            if (!ProviderName.IsValid(value))
            {
                throw new ArgumentException("The value is not a provider name.", nameof(Name));
            }

            field = value;
        }
    } = "pat";

    public string? HeaderName
    {
        get;
        init => field = value is null ? null : AuthHeaderText.Token(value, nameof(HeaderName));
    }

    public string? Prefix { get; init => field = value is null ? null : PatTokenText.Prefix(value, nameof(Prefix)); }

    public bool AllowQueryToken { get; init; }

    public int MaxTokenLength
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(MaxTokenLength));
            field = value;
        }
    } = 256;
}
