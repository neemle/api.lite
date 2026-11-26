namespace Neemle.ApiLite;

    [System.AttributeUsage(System.AttributeTargets.Method)]
    public sealed class RequireTenantOwnerOrPermissionAttribute : System.Attribute
    {
        public RequireTenantOwnerOrPermissionAttribute(string permission) { }
    }
