using Xunit;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

internal static class OpenApiProtection
{
    internal static void ValidAndEveryOperationNames(
        OpenApiValidation validation, IEnumerable<(string Verb, string Path)> operations, params string[] names)
    {
        Assert.Empty(validation.Errors);
        foreach (var (verb, path) in operations)
            Assert.Equal(names, validation.SecurityOf(verb, path).Select(r => Assert.Single(r.Schemes).Key));
    }
}
