namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiJsonPath
{
    public const string Root = "$";

    public static string Member(string parent, string name) =>
        IsPlain(name) ? parent + "." + name : parent + "['" + name + "']";

    public static string Index(string parent, int index) => parent + "[" + index + "]";

    private static bool IsPlain(string name) =>
        name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}
