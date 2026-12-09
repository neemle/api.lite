using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class LoopbackTlsTests
{
    private const SslPolicyErrors SelfSigned = SslPolicyErrors.RemoteCertificateChainErrors;

    private static readonly DateTimeOffset LongAgo = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset FarFuture = new(2099, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact(DisplayName = "[APIL-173] the certificate names 127.0.0.1, ::1 and localhost and holds its private key")]
    public void The_certificate_names_the_loopback_addresses()
    {
        using var tls = LoopbackTls.Create();

        var names = tls.Certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        Assert.Equal(["localhost"], names.EnumerateDnsNames());
        var addresses = names.EnumerateIPAddresses().Select(address => address.ToString());
        Assert.Equal(["127.0.0.1", "::1"], addresses.Order(StringComparer.Ordinal));
        Assert.True(tls.Certificate.HasPrivateKey);
        Assert.Equal(tls.Certificate.Subject, tls.Certificate.Issuer);
    }

    [Fact(DisplayName = "[APIL-173] the thumbprint is the SHA-256 hash of the certificate; two certificates differ")]
    public void The_thumbprint_is_the_sha256_hash()
    {
        using var first = LoopbackTls.Create();
        using var second = LoopbackTls.Create();

        Assert.Equal(Convert.ToHexString(SHA256.HashData(first.Certificate.RawData)), first.Sha256Thumbprint);
        Assert.NotEqual(first.Sha256Thumbprint, second.Sha256Thumbprint);
    }

    [Fact(DisplayName = "[APIL-173] the callback accepts exactly its own certificate despite the untrusted root")]
    public void The_callback_accepts_its_own_certificate()
    {
        using var tls = LoopbackTls.Create();

        Assert.True(tls.Validate(this, tls.Certificate, null, SelfSigned));
    }

    [Fact(DisplayName = "[APIL-173] the callback refuses a second ephemeral certificate")]
    public void The_callback_refuses_another_certificate()
    {
        using var trusted = LoopbackTls.Create();
        using var other = LoopbackTls.Create();

        Assert.False(trusted.Validate(this, other.Certificate, null, SelfSigned));
    }

    [Fact(DisplayName = "[APIL-173] the callback refuses its own certificate when the name does not match")]
    public void The_callback_refuses_a_name_mismatch()
    {
        using var tls = LoopbackTls.Create();

        var errors = SelfSigned | SslPolicyErrors.RemoteCertificateNameMismatch;

        Assert.False(tls.Validate(this, tls.Certificate, null, errors));
    }

    [Fact(DisplayName = "[APIL-173] the callback refuses its own certificate after its not-after date")]
    public void The_callback_refuses_an_expired_certificate()
    {
        using var expired = LoopbackTls.Create(LongAgo, LongAgo.AddDays(1));

        Assert.False(expired.Validate(this, expired.Certificate, null, SelfSigned));
    }

    [Fact(DisplayName = "[APIL-173] the callback refuses its own certificate before its not-before date")]
    public void The_callback_refuses_a_certificate_not_yet_valid()
    {
        using var early = LoopbackTls.Create(FarFuture, FarFuture.AddDays(1));

        Assert.False(early.Validate(this, early.Certificate, null, SelfSigned));
    }

    [Fact(DisplayName = "[APIL-173] the callback refuses a missing certificate")]
    public void The_callback_refuses_no_certificate()
    {
        using var tls = LoopbackTls.Create();

        Assert.False(tls.Validate(this, null, null, SslPolicyErrors.RemoteCertificateNotAvailable));
    }
}
