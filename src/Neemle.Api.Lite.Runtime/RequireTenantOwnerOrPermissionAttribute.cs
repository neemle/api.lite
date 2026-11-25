namespace Neemle.Api.Lite;

    [System.AttributeUsage(System.AttributeTargets.Method)]
    public sealed class RequireTenantOwnerOrPermissionAttribute : System.Attribute
    {
        public RequireTenantOwnerOrPermissionAttribute(string permission) { }
    }
