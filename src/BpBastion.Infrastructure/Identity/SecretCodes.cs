using System.Security.Cryptography;
using System.Text;

namespace BpBastion.Infrastructure.Identity;

/// <summary>Random secrets and their stored form. Every secret has at least 50 bits of entropy.</summary>
internal static class SecretCodes
{
    private const int TokenBytes = 32;

    /// <summary>No 0/O/1/I, so a code read from paper is not ambiguous.</summary>
    private const string RecoveryAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(TokenBytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    /// <summary>Ten characters shown as <c>XXXXX-XXXXX</c>.</summary>
    public static string NewRecoveryCode()
    {
        var raw = RandomNumberGenerator.GetString(RecoveryAlphabet, 10);
        return string.Concat(raw.AsSpan(0, 5), "-", raw.AsSpan(5));
    }

    /// <summary>Bound to the user, so equal codes of two accounts do not collide; dashes, spaces and case are ignored.</summary>
    public static byte[] HashRecoveryCode(Guid userId, string code)
    {
        var normalized = code.Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();
        return Hash(userId.ToString("N") + ":" + normalized);
    }
}
