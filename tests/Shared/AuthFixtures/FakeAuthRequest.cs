namespace Neemle.ApiLite.Tests.AuthFixtures;

public sealed record FakeAuthRequest(string Method, string Path, bool CarriedAuthorization);
