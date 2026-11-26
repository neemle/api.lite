namespace Neemle.ApiLite;

    [System.AttributeUsage(System.AttributeTargets.Method)]
    public sealed class PutAttribute : System.Attribute { public PutAttribute(string route) { } }
