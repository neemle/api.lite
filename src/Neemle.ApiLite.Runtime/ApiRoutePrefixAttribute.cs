namespace Neemle.ApiLite;

    [System.AttributeUsage(System.AttributeTargets.Assembly)]
    public sealed class ApiRoutePrefixAttribute : System.Attribute { public ApiRoutePrefixAttribute(string prefix) { } }
