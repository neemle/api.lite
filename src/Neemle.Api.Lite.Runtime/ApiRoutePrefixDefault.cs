#if APILITE_GENERATOR
namespace Neemle.Api.Lite.Generator;

internal
#else
namespace Neemle.Api.Lite;

public
#endif
static class ApiRoutePrefixDefault
{
    public const string Value = "/api/v1";
}
