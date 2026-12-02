using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace AgentOrchestrator.Api.Security;

/// <summary>
/// Resolves the HMAC key that signs and validates access tokens: the configured secret when one is
/// given, otherwise a 512-bit random key generated on first start and persisted next to the
/// database (owner-only permissions) so issued tokens stay valid across restarts.
/// </summary>
public sealed class JwtSigningKeyProvider
{
    private const int GeneratedKeyBytes = 64;

    public JwtSigningKeyProvider(IOptions<AuthOptions> options, ILogger<JwtSigningKeyProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        var jwt = options.Value.Jwt;

        byte[] material;
        if (!string.IsNullOrEmpty(jwt.SigningKey))
        {
            material = Encoding.UTF8.GetBytes(jwt.SigningKey);
            Source = "configuration";
        }
        else
        {
            material = LoadOrCreate(Path.GetFullPath(jwt.KeyFile), out var created);
            Source = created ? "generated" : "key file";
            if (created)
            {
                logger.LogWarning(
                    "No Auth:Jwt:SigningKey configured; generated a signing key at {KeyFile}. Configure a secret for multi-instance deployments.",
                    jwt.KeyFile);
            }
        }

        if (material.Length < AuthOptions.MinSigningKeyBytes)
        {
            throw new InvalidOperationException($"The JWT signing key must be at least {AuthOptions.MinSigningKeyBytes} bytes.");
        }

        Key = new SymmetricSecurityKey(material) { KeyId = Convert.ToHexString(SHA256.HashData(material))[..16] };
    }

    public SymmetricSecurityKey Key { get; }

    /// <summary>Where the key came from (for diagnostics; never the key itself).</summary>
    public string Source { get; }

    private static byte[] LoadOrCreate(string path, out bool created)
    {
        created = false;
        if (File.Exists(path))
        {
            return Convert.FromBase64String(File.ReadAllText(path).Trim());
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var key = RandomNumberGenerator.GetBytes(GeneratedKeyBytes);
        try
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, Encoding.ASCII))
            {
                writer.Write(Convert.ToBase64String(key));
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            created = true;
            return key;
        }
        catch (IOException) when (File.Exists(path))
        {
            // Another process created it first; use theirs so both validate the same tokens.
            return Convert.FromBase64String(File.ReadAllText(path).Trim());
        }
    }
}
