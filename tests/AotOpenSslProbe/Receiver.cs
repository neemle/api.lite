// APIL-227: the webhook receiver of run.sh, on the JIT runtime of the SDK image. It makes a certificate authority of
// its own for this run, writes its certificate to /certs/ca.pem, serves HTTPS as "receiver" and echoes the challenge
// of a verification whose signature is right for WEBHOOK_SECRET.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

var secret = Convert.FromBase64String(Environment.GetEnvironmentVariable("WEBHOOK_SECRET")!["whsec_".Length..]);
var now = DateTimeOffset.UtcNow;

using var authorityKey = RSA.Create(2048);
var authorityRequest = new CertificateRequest(
    "CN=apil227-probe-ca", authorityKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
authorityRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
using var authority = authorityRequest.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));

using var key = RSA.Create(2048);
var request = new CertificateRequest("CN=receiver", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
var names = new SubjectAlternativeNameBuilder();
names.AddDnsName("receiver");
request.CertificateExtensions.Add(names.Build());
request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
using var issued = request.Create(authority, now.AddHours(-12), now.AddHours(12), RandomNumberGenerator.GetBytes(8));
using var certificate = X509CertificateLoader.LoadPkcs12(issued.CopyWithPrivateKey(key).Export(X509ContentType.Pfx), null);
File.WriteAllText("/certs/ca.pem", authority.ExportCertificatePem());

var builder = WebApplication.CreateSlimBuilder();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(kestrel => kestrel.ListenAnyIP(8443, listen => listen.UseHttps(certificate)));
var app = builder.Build();

app.MapPost("/hook", async (HttpContext context) =>
{
    using var body = new MemoryStream();
    await context.Request.Body.CopyToAsync(body);
    var bytes = body.ToArray();
    var signed = Encoding.UTF8.GetBytes(
        context.Request.Headers["webhook-id"] + "." + context.Request.Headers["webhook-timestamp"] + ".");
    var expected = "v1," + Convert.ToBase64String(HMACSHA256.HashData(secret, (byte[])[.. signed, .. bytes]));
    if (context.Request.Headers["webhook-signature"] != expected)
    {
        Console.WriteLine("receiver: signature wrong");
        return Results.StatusCode(StatusCodes.Status401Unauthorized);
    }

    Console.WriteLine("receiver: signature ok");
    using var message = JsonDocument.Parse(bytes);
    var challenge = message.RootElement.GetProperty("challenge").GetString()!;
    return Results.Json(new Dictionary<string, string> { ["challenge"] = challenge });
});

await app.StartAsync();
Console.WriteLine("receiver: listening");
await app.WaitForShutdownAsync();
