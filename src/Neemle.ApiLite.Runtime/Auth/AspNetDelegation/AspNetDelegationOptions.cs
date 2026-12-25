namespace Neemle.ApiLite;

public sealed class AspNetDelegationOptions
{
    public string? SubjectClaim
    {
        get;
        init
        {
            if (value is not null) ArgumentException.ThrowIfNullOrWhiteSpace(value, nameof(SubjectClaim));
            field = value;
        }
    }

    public IReadOnlyList<string> Claims { get; init => field = Copy(value); } = [];

    private static IReadOnlyList<string> Copy(IReadOnlyList<string>? source)
    {
        ArgumentNullException.ThrowIfNull(source, nameof(Claims));
        var copy = source.ToArray();
        if (copy.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("A claim type is null or blank.", nameof(Claims));
        }

        return Array.AsReadOnly(copy);
    }
}
