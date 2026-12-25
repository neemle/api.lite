namespace Neemle.ApiLite;

public interface IPatMapper<TPat>
    where TPat : class
{
    PatMapping<TPat>? From(AuthPrincipal principal);
}
