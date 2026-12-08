namespace Neemle.ApiLite.Declarations;

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ApiLiteModelAttribute(string token, Type id, Type service) : Attribute
{
    public string Token { get; } = token;

    public Type Id { get; } = id;

    public Type Service { get; } = service;

    public string? Reach { get; set; }

    public string? Parent { get; set; }

    public string? ParentOf { get; set; }

    public string? Permission { get; set; }

    public string? Resolve { get; set; }
}
