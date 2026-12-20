using BpBastion.Application.Reminders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.Infrastructure.Reminders;

public static class ReminderRegistration
{
    /// <summary>Slot reminders for the Worker (spec 5.4.C): validated options, scan and delivery use cases and their adapters.</summary>
    public static IServiceCollection AddReminders(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = configuration.GetSection(ReminderOptions.SectionName).Get<ReminderOptions>() ?? new ReminderOptions();
        var errors = options.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(' ', errors));
        }

        services.AddSingleton(options);
        services.AddSingleton<UnmappedZoneMemory>();
        services.AddScoped<ITimeZoneCatalog, TimeZoneCatalog>();
        services.AddScoped<IMissingSlotQuery, MissingSlotQuery>();
        services.AddScoped<IReminderDispatcher, ReminderDispatcher>();
        services.AddScoped<IReminderRecipientReader, ReminderRecipientReader>();
        services.AddScoped<DispatchSlotRemindersHandler>();
        services.AddScoped<SendReminderHandler>();
        return services;
    }
}
