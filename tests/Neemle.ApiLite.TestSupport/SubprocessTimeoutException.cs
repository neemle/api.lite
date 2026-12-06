// APIL-29: the failure of a nested process that did not finish within its deadline (see BoundedProcess).
namespace Neemle.ApiLite.Tests;

internal sealed class SubprocessTimeoutException(string message) : Exception(message);
