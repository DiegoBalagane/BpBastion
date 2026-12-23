using BpBastion.Infrastructure.Messaging;
using BpBastion.Infrastructure.Persistence;
using BpBastion.Infrastructure.Reports.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client;

namespace BpBastion.Infrastructure.Observability;

/// <summary>Readiness: SQL Server answers (the inbox/outbox, the Quartz store and every use case need it).</summary>
internal sealed class DatabaseHealthCheck(BpDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            return await db.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("Database is not reachable.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy($"Database check failed ({e.GetType().Name}).");
        }
    }
}

/// <summary>
/// Readiness: an AMQP connection with the application's credentials can be opened. Opened per probe and closed again,
/// so the check also notices a broker that restarted or revoked the credentials, not only a live bus object.
/// </summary>
internal sealed class RabbitMqHealthCheck(MessagingOptions options) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var rabbit = options.RabbitMq;
        var factory = new ConnectionFactory
        {
            HostName = rabbit.Host,
            Port = rabbit.Port,
            VirtualHost = rabbit.VirtualHost,
            UserName = rabbit.Username,
            Password = rabbit.Password,
            ClientProvidedName = "bpbastion-health",
            RequestedConnectionTimeout = TimeSpan.FromSeconds(3),
        };

        try
        {
            await using var connection = await factory.CreateConnectionAsync(cancellationToken);
            return connection.IsOpen ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("RabbitMQ connection is not open.");
        }
        catch (Exception e) when (e is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Type only: the message of a connection failure carries the host and sometimes the user name.
            return HealthCheckResult.Unhealthy($"RabbitMQ is not reachable ({e.GetType().Name}).");
        }
    }
}

public static class HealthCheckRegistration
{
    public const string ReadyTag = "ready";

    /// <summary>Readiness checks of spec 5.10 (SQL Server, RabbitMQ, report storage write). Liveness has no checks at all.</summary>
    public static IServiceCollection AddBpHealthChecks(this IServiceCollection services, bool includeRabbitMq = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        var checks = services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("database", HealthStatus.Unhealthy, [ReadyTag], TimeSpan.FromSeconds(5));
        if (includeRabbitMq)
        {
            checks.AddCheck<RabbitMqHealthCheck>("rabbitmq", HealthStatus.Unhealthy, [ReadyTag], TimeSpan.FromSeconds(5));
        }

        checks.AddCheck<ReportStorageHealthCheck>("report-storage", HealthStatus.Unhealthy, [ReadyTag], TimeSpan.FromSeconds(5));
        return services;
    }
}
