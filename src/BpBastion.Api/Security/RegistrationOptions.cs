namespace BpBastion.Api.Security;

/// <summary><c>Registration:Enabled</c>: open self-registration. Off outside Development unless set (ADR 0039).</summary>
internal sealed record RegistrationOptions(bool Enabled)
{
    public const string EnabledKey = "Registration:Enabled";

    public static RegistrationOptions Load(IConfiguration configuration, bool isDevelopment) =>
        new(configuration.GetValue(EnabledKey, isDevelopment));
}
