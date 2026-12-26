#if APILITE_GENERATOR
namespace Neemle.ApiLite.Generator;
#else
namespace Neemle.ApiLite;
#endif

internal static class SecurityMarker
{
    internal const string SchemeName = "@apilite.rest";

    internal const string Sentinel = "[{\"" + SchemeName + "\":[]}]";

    // The parameterised form, for an action that declares [Authorize(Scheme = ...)]: the list as written stands between
    // the two. ':' and ',' are in no provider name, so the form names no scheme a provider could declare.
    internal const string ListPrefix = "[{\"" + SchemeName + ":";

    internal const string ListSuffix = "\":[]}]";
}
