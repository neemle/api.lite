using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Neemle.ApiLite.Tests;

public abstract class ReflectiveJsonContext : JsonSerializerContext
{
    private static readonly JsonSerializerOptions Web =
        new(JsonSerializerDefaults.Web) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    protected ReflectiveJsonContext() : base(null) { }

    protected override JsonSerializerOptions? GeneratedSerializerOptions => null;

    public override JsonTypeInfo? GetTypeInfo(Type type) => Web.GetTypeInfo(type);

    protected static JsonTypeInfo<T> Info<T>() => (JsonTypeInfo<T>)Web.GetTypeInfo(typeof(T));
}
