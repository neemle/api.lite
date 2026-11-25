namespace Neemle.Api.Lite;

    [System.AttributeUsage(System.AttributeTargets.Method)]
    public sealed class PutAttribute : System.Attribute { public PutAttribute(string route) { } }
