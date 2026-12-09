using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Neemle.ApiLite.Tests;

public sealed class LoopbackTls : IDisposable
{
    private const string SubjectName = "CN=localhost";
    private const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";

    private LoopbackTls(X509Certificate2 certificate)
    {
        Certificate = certificate;
        Sha256Thumbprint = Sha256Of(certificate);
    }

    public X509Certificate2 Certificate { get; }

    public string Sha256Thumbprint { get; }

    public static LoopbackTls Create()
    {
        var now = TimeProvider.System.GetUtcNow();
        return Create(now.AddMinutes(-5), now.AddHours(1));
    }

    public static LoopbackTls Create(DateTimeOffset notBefore, DateTimeOffset notAfter)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(SubjectName, key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension([new Oid(ServerAuthentication)], false));
        request.CertificateExtensions.Add(LoopbackNames().Build());
        return new LoopbackTls(request.CreateSelfSigned(notBefore, notAfter));
    }

    public bool Validate(object sender, X509Certificate? presented, X509Chain? chain, SslPolicyErrors errors)
    {
        if (presented is null)
            return false;
        using var certificate = X509CertificateLoader.LoadCertificate(presented.GetRawCertData());
        var sameCertificate = Sha256Of(certificate) == Sha256Thumbprint;
        var nameMatches = !errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch);
        var now = TimeProvider.System.GetUtcNow();
        var withinValidity = now >= certificate.NotBefore && now <= certificate.NotAfter;
        return sameCertificate && nameMatches && withinValidity;
    }

    public SocketsHttpHandler CreateClientHandler()
    {
        var handler = new SocketsHttpHandler();
        handler.SslOptions.RemoteCertificateValidationCallback = Validate;
        return handler;
    }

    public void Dispose() => Certificate.Dispose();

    private static string Sha256Of(X509Certificate2 certificate) =>
        Convert.ToHexString(certificate.GetCertHash(HashAlgorithmName.SHA256));

    private static SubjectAlternativeNameBuilder LoopbackNames()
    {
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        names.AddIpAddress(IPAddress.IPv6Loopback);
        names.AddDnsName("localhost");
        return names;
    }
}
