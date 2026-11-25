namespace Neemle.Api.Lite;

    [System.AttributeUsage(System.AttributeTargets.Assembly)]
    public sealed class ApiRoutePrefixAttribute : System.Attribute { public ApiRoutePrefixAttribute(string prefix) { } }
