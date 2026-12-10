// APIL-27 FULL round 2 (reviewer artifact A13)
using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpRegistrationNamedArgumentsAttackTests
{
private static Diagnostic[] CompileRegistration(
string arguments)
{
var source = DeclaredVariant(
$$"""
public static class RegistrationConsumer
{
public static ApiLiteMcpHostRegistration Create()
=> new ApiLiteMcpHostRegistration(
{{arguments}});
}
""");

var references =
GeneratorCompileHarness.PlatformReferencesWith(
new[]
{
"Neemle.ApiLite.Runtime.dll",
"Neemle.ApiLite.UnitTests.dll"
}
.Select(file => Path.Combine(
AppContext.BaseDirectory,
file)));

var compilation =
GeneratorCompileHarness.Compile(
"RegistrationCompatibility"
+ Guid.NewGuid().ToString("N"),
source,
references,
uniqueName: false);

return compilation.GetDiagnostics()
.Where(d => d.Severity == DiagnosticSeverity.Error)
.ToArray();
}

[Fact]
public void Existing_named_argument_consumers_still_compile()
{
var positional = CompileRegistration(
"""
"fixture",
"Sec.SecMcp",
_ => new SecMcp()
""");

Assert.Empty(positional);

var fourNamedArguments = CompileRegistration(
"""
Assembly: "fixture",
Host: "Sec.SecMcp",
Create: _ => new SecMcp(),
Requires: null
""");

Assert.Empty(fourNamedArguments);

var originalNamedArguments = CompileRegistration(
"""
Assembly: "fixture",
Host: "Sec.SecMcp",
Create: _ => new SecMcp()
""");

Assert.Empty(originalNamedArguments);
}
}
