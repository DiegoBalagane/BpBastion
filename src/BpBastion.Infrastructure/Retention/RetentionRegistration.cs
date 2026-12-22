using BpBastion.Application.Retention;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.Infrastructure.Retention;

public static class RetentionRegistration
{
    /// <summary>
    /// Worker only: validated options, the store and the use case. Needs the persistence and the report storage
    /// registered by the same process.
    /// </summary>
    public static RetentionOptions AddRetention(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = configuration.GetSection(RetentionOptions.SectionName).Get<RetentionOptions>() ?? new RetentionOptions();
        var errors = options.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(' ', errors));
        }

        services.AddSingleton(options);
        services.AddScoped<IRetentionStore, RetentionStore>();
        services.AddScoped<ApplyRetentionHandler>();
        return options;
    }
}
