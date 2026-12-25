namespace Neemle.ApiLite.Tests;

internal static class CurrentUserRefusal
{
    internal const string Text = "the current user's identifier is not a GUID";

    internal const string Body = "{\"error\":\"" + Text + "\"}";
}
