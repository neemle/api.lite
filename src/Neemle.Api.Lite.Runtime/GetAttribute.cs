namespace Neemle.Api.Lite;

    [System.AttributeUsage(System.AttributeTargets.Method)]
    public sealed class GetAttribute : System.Attribute { public GetAttribute(string route) { } }
