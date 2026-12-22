using BpBastion.Application.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.Infrastructure.Identity;

public static class AccountEmailRegistration
{
    public const string PublicBaseUrlKey = "App:PublicBaseUrl";

    private const string DevelopmentBaseUrl = "http://localhost:5173";

    /// <summary>Account e-mails in the Worker. Needs the notification sender; fails fast without a public URL.</summary>
    public static IServiceCollection AddAccountEmails(
        this IServiceCollection services,
        IConfiguration configuration,
        bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var raw = configuration[PublicBaseUrlKey];
        if (string.IsNullOrWhiteSpace(raw) && isDevelopment)
        {
            raw = DevelopmentBaseUrl;
        }

        if (!Uri.TryCreate(raw, UriKind.Absolute, out var url)
            || url.Scheme is not ("http" or "https")
            || url.Query.Length > 0
            || url.Fragment.Length > 0)
        {
            throw new InvalidOperationException(
                $"{PublicBaseUrlKey} must be the absolute http(s) address of the web app, without query or fragment.");
        }

        services.AddSingleton(new AccountLinkOptions(url));
        services.AddScoped<IAccountEmailSource, AccountEmailSource>();
        services.AddScoped<SendAccountEmailHandler>();
        return services;
    }
}
