namespace Neemle.ApiLite;

    [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Method)]
    public sealed class RequirePermissionAttribute : System.Attribute { public RequirePermissionAttribute(string permission) { } }
