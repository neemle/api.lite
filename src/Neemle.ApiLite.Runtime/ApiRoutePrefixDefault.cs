#if APILITE_GENERATOR
namespace Neemle.ApiLite.Generator;

internal
#else
namespace Neemle.ApiLite;

public
#endif
static class ApiRoutePrefixDefault
{
    public const string Value = "/api/v1";
}
