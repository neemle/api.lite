#if APILITE_GENERATOR
namespace Neemle.ApiLite.Generator;
#else
namespace Neemle.ApiLite;
#endif

internal static class SecurityMarker
{
    internal const string SchemeName = "@apilite.rest";

    internal const string Sentinel = "[{\"" + SchemeName + "\":[]}]";
}
