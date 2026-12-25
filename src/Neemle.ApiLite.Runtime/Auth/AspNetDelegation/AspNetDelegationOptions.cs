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

    public IReadOnlyList<string> Claims { get; init => field = AuthPrincipal.Copy(value, nameof(Claims)); } = [];
}
