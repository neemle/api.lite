namespace Neemle.ApiLite;

internal static class SecurityMarker
{
    internal const string SchemeName = "@apilite.rest";

    internal const string Sentinel = "[{\"" + SchemeName + "\":[]}]";

    internal const string TransitionalBearerAlias = "[{\"bearer\":[]}]";
}
