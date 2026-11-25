namespace Neemle.Api.Lite;

[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class AuditPermissionDenialAttribute(string entityType, string attempted) : Attribute
{
    public string EntityType { get; } = entityType;
    public string Attempted { get; } = attempted;
    public string? EntityIdRouteParameter { get; set; }
}
