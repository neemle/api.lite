namespace Neemle.Api.Lite;

    [System.AttributeUsage(System.AttributeTargets.Method)]
    public sealed class PostAttribute : System.Attribute { public PostAttribute(string route) { } }
