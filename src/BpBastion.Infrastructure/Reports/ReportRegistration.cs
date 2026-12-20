using BpBastion.Application.Reports;
using BpBastion.Infrastructure.Persistence.Reads;
using BpBastion.Infrastructure.Reports.Pdf;
using BpBastion.Infrastructure.Reports.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.Infrastructure.Reports;

public static class ReportRegistration
{
    /// <summary>
    /// Report file storage (Api: download and GDPR erasure; Worker: the steps). Options are validated at startup;
    /// outside Development <c>Reports:Storage:RootPath</c> is mandatory (ADR 0023).
    /// </summary>
    public static IServiceCollection AddReportStorage(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton(ReportStorageOptions.Load(configuration, isDevelopment));
        services.AddSingleton<IReportStorage, LocalReportStorage>();
        services.AddTransient<ReportStorageHealthCheck>();
        return services;
    }

    /// <summary>The Worker's side of the report saga: data reader, renderer, recipient reader and the three step handlers.</summary>
    public static IServiceCollection AddReportSteps(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString(DependencyInjection.ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{DependencyInjection.ConnectionStringName}' is not configured.");

        services.AddReportStorage(configuration, isDevelopment);
        services.AddScoped<IReadConnectionFactory>(sp => ReadConnectionFactory.Create(sp, connectionString));
        services.AddScoped<IReportRequests, ReportRequests>();
        services.AddScoped<IReportDataReader, ReportDataReader>();
        services.AddScoped<IReportRecipientReader, ReportRecipientReader>();
        services.AddSingleton<IReportRenderer, QuestPdfReportRenderer>();
        services.AddScoped<CollectReportDataHandler>();
        services.AddScoped<RenderReportPdfHandler>();
        services.AddScoped<SendReportEmailHandler>();
        return services;
    }
}
