using System.Globalization;
using System.Reflection;
using BpBastion.Application.Abstractions;
using BpBastion.Infrastructure.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Sinks.OpenTelemetry;

namespace BpBastion.Infrastructure.Observability;

public static class ObservabilityRegistration
{
    /// <summary>
    /// Serilog (structured, redacted, trace-correlated) as the only logging provider. Console always; OTLP to the Aspire
    /// Dashboard when an endpoint is configured. Every event passes <see cref="RedactingSink"/> before it reaches a sink.
    /// </summary>
    public static WebApplicationBuilder AddBpLogging(this WebApplicationBuilder builder, string serviceName)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = LoadOptions(builder.Configuration);
        var otlp = options.ResolveOtlpEndpoint(Environment.GetEnvironmentVariable);
        var isDevelopment = builder.Environment.IsDevelopment();
        var environmentName = builder.Environment.EnvironmentName;

        builder.Services.AddSerilog((_, configuration) =>
        {
            var sinks = new LoggerConfiguration().MinimumLevel.Verbose();
            if (isDevelopment)
            {
                sinks.WriteTo.Console(
                    outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} {Properties:j}{NewLine}",
                    formatProvider: CultureInfo.InvariantCulture);
            }
            else
            {
                sinks.WriteTo.Console(new Serilog.Formatting.Compact.RenderedCompactJsonFormatter());
            }

            if (otlp is not null)
            {
                sinks.WriteTo.OpenTelemetry(o =>
                {
                    o.Endpoint = otlp.ToString();
                    o.Protocol = OtlpProtocol.Grpc;
                    o.ResourceAttributes = new Dictionary<string, object>
                    {
                        ["service.name"] = serviceName,
                        ["deployment.environment.name"] = environmentName,
                    };
                });
            }

            configuration
                .ReadFrom.Configuration(builder.Configuration)
                .Enrich.With(new ActivityEnricher(serviceName))
                .WriteTo.Sink(new RedactingSink(sinks.CreateLogger()));
        });

        return builder;
    }

    /// <summary>
    /// Request log line (method, route, status, duration) without query string or headers. Health probes are logged at
    /// Debug only so they do not drown the log.
    /// </summary>
    public static WebApplication UseBpRequestLogging(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseSerilogRequestLogging(o =>
        {
            o.GetLevel = (context, _, exception) =>
                context.Request.Path.StartsWithSegments("/health") ? LogEventLevel.Debug
                : exception is not null || context.Response.StatusCode >= 500 ? LogEventLevel.Error
                : LogEventLevel.Information;
        });
        return app;
    }

    /// <summary>
    /// OpenTelemetry traces and metrics (spec 5.10): ASP.NET Core, HttpClient, SqlClient, MassTransit (source and meter) and
    /// the application's own instruments. Exported over OTLP when an endpoint is configured; the sampling ratio is
    /// <c>Telemetry:Tracing:SampleRatio</c>. Registers the metrics, the queue-length snapshot and, for the Worker, the poller.
    /// </summary>
    public static IServiceCollection AddBpTelemetry(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        string serviceName,
        bool pollQueueLengths = false)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var options = LoadOptions(configuration);
        var otlp = options.ResolveOtlpEndpoint(Environment.GetEnvironmentVariable);
        var version = typeof(ObservabilityRegistration).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";

        services.AddSingleton(options);
        services.AddSingleton<QueueLengthSnapshot>();
        services.AddSingleton<BpMetrics>();
        services.AddSingleton<IBpMetrics>(sp => sp.GetRequiredService<BpMetrics>());
        if (pollQueueLengths)
        {
            services.AddHostedService<RabbitMqQueueLengthMonitor>();
        }

        var telemetry = services.AddOpenTelemetry()
            .ConfigureResource(r => r
                .AddService(serviceName, serviceVersion: version)
                .AddAttributes([new KeyValuePair<string, object>("deployment.environment.name", environment.EnvironmentName)]))
            .WithTracing(t =>
            {
                t.AddAspNetCoreInstrumentation(o =>
                    {
                        o.Filter = context => !context.Request.Path.StartsWithSegments("/health");
                        o.RecordException = false;
                    })
                    .AddHttpClientInstrumentation(o =>
                    {
                        o.FilterHttpRequestMessage = request => !request.Options.TryGetValue(RabbitMqQueueLengthMonitor.SuppressTracing, out var suppress) || !suppress;
                        o.RecordException = false;
                    })
                    .AddSqlClientInstrumentation(o =>
                    {
                        o.RecordException = false;
                    })
                    .AddSource(BpTelemetry.MassTransitSourceName, BpTelemetry.ActivitySourceName)
                    .SetSampler(new OrphanDatabaseSpanSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(options.Tracing.SampleRatio))));
            })
            .WithMetrics(m => m
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddMeter(BpTelemetry.MassTransitSourceName, BpMetrics.MeterName));

        if (otlp is not null)
        {
            telemetry.UseOtlpExporter(OtlpExportProtocol.Grpc, otlp);
        }

        return services;
    }

    private static TelemetryOptions LoadOptions(IConfiguration configuration)
    {
        var options = configuration.GetSection(TelemetryOptions.SectionName).Get<TelemetryOptions>() ?? new TelemetryOptions();
        var errors = options.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(' ', errors));
        }

        return options;
    }
}
