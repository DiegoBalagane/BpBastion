using BpBastion.Application.Abstractions;
using BpBastion.Application.Analysis;
using BpBastion.Application.Measurements;
using BpBastion.Application.Settings;
using BpBastion.Application.Statistics;
using BpBastion.Domain.Analysis;
using BpBastion.Infrastructure.Events;
using BpBastion.Infrastructure.Persistence;
using BpBastion.Infrastructure.Persistence.Reads;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BpBastion.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "BpBastion";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException(
                $"Connection string '{ConnectionStringName}' is not configured. "
                + "Set ConnectionStrings__BpBastion (environment variable or user-secrets).");

        services.TryAddSingleton(TimeProvider.System);

        services.AddDbContext<BpDbContext>(options => options.UseSqlServer(
            connectionString,
            sql =>
            {
                sql.MigrationsHistoryTable("__EFMigrationsHistory", BpDbContext.Schema);
                sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SingleQuery);
                sql.EnableRetryOnFailure();
            }));

        services.AddScoped<IMeasurementDayRepository, MeasurementDayRepository>();
        services.AddScoped<IUserSettingsReader, UserSettingsReader>();
        services.AddScoped<IAlertRepository, AlertRepository>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped<ITransactionRunner, EfTransactionRunner>();
        services.AddScoped<IMeasurementDataPurger, MeasurementDataPurger>();
        services.AddScoped<IDomainEventDispatcher, InProcessDomainEventDispatcher>();

        // Dapper read side (ADR 0014): its own scoped connection, one round trip per query.
        services.AddScoped<IReadConnectionFactory>(_ => new ReadConnectionFactory(connectionString));
        services.AddScoped<IHistoryQuery, HistoryQuery>();
        services.AddScoped<IStatsQuery, StatsQuery>();
        services.AddScoped<IMeasurementHistory, MeasurementHistory>();

        return services;
    }

    /// <summary>Applies pending migrations. Call only in Development (NFR-OPS); production migrates via a deploy step.</summary>
    public static async Task MigrateDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BpDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}
