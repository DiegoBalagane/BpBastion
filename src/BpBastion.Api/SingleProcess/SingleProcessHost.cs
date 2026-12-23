using BpBastion.Api.Dev;
using BpBastion.Infrastructure.Messaging;
using BpBastion.Infrastructure.Observability;
using BpBastion.Infrastructure.Reports.Storage;
using BpBastion.Worker;
using MassTransit;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BpBastion.Api.SingleProcess;

/// <summary>
/// ADR 0044: one process for a small shared host. Consumers and jobs run beside the endpoints over the in-memory bus, no
/// e-mail is sent and the ML.NET detectors are left out. Compiled only with <c>-p:BpSingleProcess=true</c>.
/// </summary>
internal static class SingleProcessHost
{
    /// <summary>Settings that define this build; call before anything reads them.</summary>
    public static void ConfigureSingleProcess(this WebApplicationBuilder builder)
    {
        builder.Configuration["Messaging:Transport"] = nameof(MessagingTransport.InMemory);
        builder.Configuration["Notifications:Disabled"] = "true";
        builder.Configuration["Database:MigrateOnStartup"] = "true";
        builder.Configuration["Jwt:Issuer"] ??= "bpbastion";
        builder.Configuration["Jwt:Audience"] ??= "bpbastion-api";

        var rootKey = ReportStorageOptions.SectionName + ":RootPath";
        if (string.IsNullOrWhiteSpace(builder.Configuration[rootKey]))
        {
            builder.Configuration[rootKey] = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "reports");
        }

        builder.Services.AddBpHealthChecks(includeRabbitMq: false);
        // Kestrel's body limit does not apply when IIS hosts the process.
        builder.Services.Configure<IISServerOptions>(o => o.MaxRequestBodySize = Security.ApiHardening.MaxRequestBodyBytes);
    }

    public static void AddSingleProcess(this WebApplicationBuilder builder)
    {
        builder.AddBpBackground(includeMl: false);
        builder.Services.AddBpMessaging(
            builder.Configuration,
            MessagingRole.Consumer,
            (x, _) => x.AddBpConsumers(includeMl: false),
            (_, cfg) => cfg.UsePublishMessageScheduler(),
            busOutbox: true);

        builder.Services.TryAddScoped<DevSeedService>();
        builder.Services.AddHostedService<DemoAccountSeeder>();
    }
}
