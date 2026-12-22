using System.Security.Cryptography;
using System.Text;

namespace BpBastion.Api.Security;

/// <summary>
/// Section "Jwt". The signing key comes from the environment or user-secrets only; it is never committed.
/// Outside Development a missing, short or placeholder key stops the host at startup. In Development a missing key is replaced
/// by a random one that lives as long as the process (tokens die with a restart), so no secret exists in the repo.
/// </summary>
internal sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public const int MinimumKeyBytes = 32;

    /// <summary>How the value in deploy/.env.example starts: long enough to pass the length check, but public.</summary>
    private const string PlaceholderPrefix = "change-me";

    public string Issuer { get; init; } = string.Empty;

    public string Audience { get; init; } = string.Empty;

    public string SigningKey { get; init; } = string.Empty;

    public int AccessTokenMinutes { get; init; } = 10;

    public byte[] KeyBytes => Encoding.UTF8.GetBytes(SigningKey);

    public static JwtOptions Load(IConfiguration configuration, bool isDevelopment)
    {
        var section = configuration.GetSection(SectionName);
        var options = new JwtOptions
        {
            Issuer = section["Issuer"] ?? string.Empty,
            Audience = section["Audience"] ?? string.Empty,
            SigningKey = section["SigningKey"] ?? string.Empty,
            AccessTokenMinutes = section.GetValue("AccessTokenMinutes", 10),
        };

        if (isDevelopment && options.SigningKey.Length == 0)
        {
            options = new JwtOptions
            {
                Issuer = options.Issuer,
                Audience = options.Audience,
                AccessTokenMinutes = options.AccessTokenMinutes,
                SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
            };
        }

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(options.Issuer))
        {
            errors.Add("Jwt:Issuer is required.");
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            errors.Add("Jwt:Audience is required.");
        }

        if (options.KeyBytes.Length < MinimumKeyBytes)
        {
            errors.Add($"Jwt:SigningKey is required and must be at least {MinimumKeyBytes} bytes (set it via environment or user-secrets).");
        }

        if (!isDevelopment && options.SigningKey.StartsWith(PlaceholderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("Jwt:SigningKey is still the placeholder of .env.example; generate a random key.");
        }

        if (options.AccessTokenMinutes is < 1 or > 60)
        {
            errors.Add("Jwt:AccessTokenMinutes must be 1-60.");
        }

        return errors.Count > 0 ? throw new InvalidOperationException(string.Join(' ', errors)) : options;
    }
}
