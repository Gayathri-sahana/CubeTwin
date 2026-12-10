using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using CubeTwin.Api.Services.Auth;
using Xunit;

namespace CubeTwin.Api.Tests;

public class DataProtectionCertificateTests : IDisposable
{
    private readonly string _tempDir;

    public DataProtectionCertificateTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cubetwin-dp-cert-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static byte[] CreateTestPfxBytes(string password)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=CubeTwin-DP-Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        return cert.Export(X509ContentType.Pfx, password);
    }

    [Fact]
    public void LoadProductionCertificate_LoadsRawBinaryPfx()
    {
        const string password = "test-pfx-password";
        var pfxBytes = CreateTestPfxBytes(password);
        var path = Path.Combine(_tempDir, "binary.pfx");
        File.WriteAllBytes(path, pfxBytes);

        using var loaded = DataProtectionConfiguration.LoadProductionCertificate(path, password);

        Assert.True(loaded.HasPrivateKey);
        Assert.Equal("CN=CubeTwin-DP-Test", loaded.Subject);
    }

    [Fact]
    public void LoadProductionCertificate_LoadsBase64EncodedPfx()
    {
        const string password = "test-pfx-password";
        var pfxBytes = CreateTestPfxBytes(password);
        var base64 = Convert.ToBase64String(pfxBytes);
        var path = Path.Combine(_tempDir, "base64.pfx");
        File.WriteAllText(path, base64 + "\n", Encoding.UTF8);

        using var loaded = DataProtectionConfiguration.LoadProductionCertificate(path, password);

        Assert.True(loaded.HasPrivateKey);
        Assert.Equal("CN=CubeTwin-DP-Test", loaded.Subject);
    }

    [Fact]
    public void LoadProductionCertificate_WrongPassword_ThrowsCryptographicExceptionWithoutLeakingPassword()
    {
        const string realPassword = "super-secret-password";
        var pfxBytes = CreateTestPfxBytes(realPassword);
        var path = Path.Combine(_tempDir, "base64-wrong-pw.pfx");
        File.WriteAllText(path, Convert.ToBase64String(pfxBytes), Encoding.UTF8);

        var ex = Assert.ThrowsAny<CryptographicException>(() =>
            DataProtectionConfiguration.LoadProductionCertificate(path, "wrong-password"));

        Assert.DoesNotContain(realPassword, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("wrong-password", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadProductionCertificate_InvalidBase64_ThrowsInvalidOperationExceptionWithoutLeakingContent()
    {
        const string badSecret = "NOT_VALID_BASE64_SECRET_PAYLOAD!";
        var path = Path.Combine(_tempDir, "invalid.pfx");
        File.WriteAllText(path, badSecret, Encoding.UTF8);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            DataProtectionConfiguration.LoadProductionCertificate(path, "any"));

        Assert.DoesNotContain(badSecret, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadProductionCertificate_EmptyFile_ThrowsInvalidOperationException()
    {
        var path = Path.Combine(_tempDir, "empty.pfx");
        File.WriteAllBytes(path, []);

        Assert.Throws<InvalidOperationException>(() =>
            DataProtectionConfiguration.LoadProductionCertificate(path, "any"));
    }
}
