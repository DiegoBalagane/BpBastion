using BpBastion.Application.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.Infrastructure.Notifications;

public static class NotificationRegistration
{
    /// <summary>
    /// E-mail notifications for the Worker: validated SMTP options, the SMTP sender (or the Development-only failing
    /// one), the recipient reader and the use case. Options are validated at startup, so a bad config fails fast.
    /// </summary>
    public static IServiceCollection AddNotifications(
        this IServiceCollection services,
        IConfiguration configuration,
        bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = configuration.GetSection(NotificationOptions.SectionName).Get<NotificationOptions>() ?? new NotificationOptions();
        var errors = options.Validate(isDevelopment);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(' ', errors));
        }

        services.AddSingleton(options);
        if (options.Disabled)
        {
            services.AddSingleton<INotificationSender, DisabledNotificationSender>();
        }
        else if (options.SimulateDeliveryFailure)
        {
            services.AddSingleton<INotificationSender, FailingNotificationSender>();
        }
        else
        {
            services.AddSingleton<INotificationSender, SmtpNotificationSender>();
        }

        services.AddScoped<IAlertNotificationReader, AlertNotificationReader>();
        services.AddScoped<SendAlertNotificationHandler>();
        return services;
    }
}
