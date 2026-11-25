namespace Neemle.Api.Lite;

    [System.AttributeUsage(System.AttributeTargets.Method)]
    public sealed class DeleteAttribute : System.Attribute { public DeleteAttribute(string route) { } }
