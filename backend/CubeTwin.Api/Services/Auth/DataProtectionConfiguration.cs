using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;

namespace CubeTwin.Api.Services.Auth;

/// <summary>
/// Persistent ASP.NET Core Data Protection configuration for auth cookies, antiforgery tokens,
/// and Identity invitation tokens.
/// <para>
/// Keys are stored outside the repository and outside temporary directories so restarts do not
/// invalidate sessions or pending invitations. Old keys are retained automatically during rotation
/// to decrypt existing cookies and tokens; losing the key ring invalidates all active cookies,
/// invitation tokens, and antiforgery tokens.
/// </para>
/// <para>
/// Multi-instance scale-out requires a shared protected key ring (e.g. a shared encrypted volume,
/// database key store, or cloud key vault) using the same <see cref="ApplicationName"/>.
/// </para>
/// </summary>
public static class DataProtectionConfiguration
{
    public const string ApplicationName = "CubeTwin";
    public const string SectionName = "DataProtection";
    public const string KeyDirectoryConfigKey = "DataProtection:KeyDirectory";
    public const string CertificatePathConfigKey = "DataProtection:CertificatePath";
    public const string CertificatePasswordConfigKey = "DataProtection:CertificatePassword";

    public static string ResolveKeyDirectory(IConfiguration configuration, IHostEnvironment environment)
    {
        var configured = configuration[KeyDirectoryConfigKey]?.Trim();

        if (!environment.IsDevelopment())
        {
            if (string.IsNullOrWhiteSpace(configured))
            {
                throw new InvalidOperationException(
                    $"Production requires '{KeyDirectoryConfigKey}' to point to a persistent key directory outside the repository and temp folders.");
            }

            if (!Path.IsPathRooted(configured))
            {
                throw new InvalidOperationException(
                    $"'{KeyDirectoryConfigKey}' must be an absolute path in Production.");
            }

            if (IsInsideTempDirectory(configured))
            {
                throw new InvalidOperationException(
                    $"'{KeyDirectoryConfigKey}' must not point inside a temporary directory.");
            }

            if (IsInsideDirectory(configured, environment.ContentRootPath))
            {
                throw new InvalidOperationException(
                    $"'{KeyDirectoryConfigKey}' must not point inside the application/repository directory.");
            }

            return Path.GetFullPath(configured);
        }

        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (IsInsideTempDirectory(configured))
            {
                throw new InvalidOperationException(
                    $"'{KeyDirectoryConfigKey}' must not point inside a temporary directory.");
            }

            if (IsInsideDirectory(configured, environment.ContentRootPath))
            {
                throw new InvalidOperationException(
                    $"'{KeyDirectoryConfigKey}' must not point inside the application/repository directory.");
            }

            return Path.GetFullPath(configured);
        }

        return GetDefaultLocalDevKeyDirectory();
    }

    public static string GetDefaultLocalDevKeyDirectory()
    {
        if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, "Library", "Application Support", "CubeTwin", "DataProtectionKeys");
        }

        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "CubeTwin", "DataProtectionKeys");
        }

        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userHome, ".local", "share", "CubeTwin", "DataProtectionKeys");
    }

    public static IDataProtectionBuilder AddCubeTwinDataProtection(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var keyDirectory = ResolveKeyDirectory(configuration, environment);
        EnsureSecureKeyDirectory(keyDirectory);

        var dp = services.AddDataProtection()
            .SetApplicationName(ApplicationName)
            .PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));

        if (environment.IsDevelopment())
        {
            // On Windows local development, protect keys with current-user DPAPI.
            // Never use Windows DPAPI on macOS or Linux (rely on 0700 filesystem permissions in local dev).
            if (OperatingSystem.IsWindows())
            {
                dp.ProtectKeysWithDpapi(protectToLocalMachine: false);
            }
        }
        else
        {
            var certPath = configuration[CertificatePathConfigKey]?.Trim();
            if (string.IsNullOrWhiteSpace(certPath))
            {
                throw new InvalidOperationException(
                    $"Production requires '{CertificatePathConfigKey}' to configure explicit encryption-at-rest for Data Protection keys.");
            }

            if (!File.Exists(certPath))
            {
                throw new InvalidOperationException(
                    $"Data Protection certificate file configured at '{CertificatePathConfigKey}' was not found.");
            }

            var certPassword = configuration[CertificatePasswordConfigKey];
            var certificate = X509CertificateLoader.LoadPkcs12FromFile(certPath, certPassword);
            dp.ProtectKeysWithCertificate(certificate);
        }

        return dp;
    }

    private static void EnsureSecureKeyDirectory(string path)
    {
        Directory.CreateDirectory(path);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static bool IsInsideTempDirectory(string path) =>
        IsInsideDirectory(path, Path.GetTempPath());

    private static bool IsInsideDirectory(string candidatePath, string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory))
            return false;

        var fullCandidate = Path.GetFullPath(candidatePath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var fullBase = Path.GetFullPath(baseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        return string.Equals(fullCandidate, fullBase, comparison)
            || fullCandidate.StartsWith(fullBase + Path.DirectorySeparatorChar, comparison);
    }
}
