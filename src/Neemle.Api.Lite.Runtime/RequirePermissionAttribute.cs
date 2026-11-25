namespace Neemle.Api.Lite;

    [System.AttributeUsage(System.AttributeTargets.Method)]
    public sealed class RequirePermissionAttribute : System.Attribute { public RequirePermissionAttribute(string permission) { } }
