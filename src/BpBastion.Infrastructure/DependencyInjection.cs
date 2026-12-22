using BpBastion.Application.Abstractions;
using BpBastion.Application.Analysis;
using BpBastion.Application.Identity;
using BpBastion.Application.Measurements;
using BpBastion.Application.Privacy;
using BpBastion.Application.Settings;
using BpBastion.Application.Statistics;
using BpBastion.Domain.Analysis;
using BpBastion.Infrastructure.Events;
using BpBastion.Infrastructure.Identity;
using BpBastion.Infrastructure.Messaging;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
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
        var connectionString = AddPersistenceCore(services, configuration);

        AddIdentityStores(services, configuration);

        services.AddScoped<IUserSettingsRepository, UserSettingsRepository>();
        services.AddScoped<IUserDataEraser, UserDataEraser>();
        services.AddScoped<IUserDataExporter, UserDataExporter>();
        services.AddScoped<IMeasurementDayRepository, MeasurementDayRepository>();
        services.AddScoped<IUserSettingsReader, UserSettingsReader>();
        services.AddScoped<IAlertRepository, AlertRepository>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped<ITransactionRunner, EfTransactionRunner>();
        services.AddScoped<IMeasurementDataPurger, MeasurementDataPurger>();
        services.AddScoped<IDomainEventDispatcher, InProcessDomainEventDispatcher>();
        services.AddScoped<BpBastion.Application.Reports.IReportRequests, Reports.ReportRequests>();

        // Dapper read side (ADR 0014): its own scoped connection, one round trip per query.
        services.AddScoped<IReadConnectionFactory>(sp => ReadConnectionFactory.Create(sp, connectionString));
        services.AddScoped<IHistoryQuery, HistoryQuery>();
        services.AddScoped<IStatsQuery, StatsQuery>();
        services.AddScoped<IMeasurementHistory, MeasurementHistory>();

        return services;
    }

    /// <summary>
    /// <see cref="BpDbContext"/> with the outbox bridge only, for processes that need the inbox/outbox tables but none
    /// of the Api's use cases (the Worker).
    /// </summary>
    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        AddPersistenceCore(services, configuration);
        return services;
    }

    private static string AddPersistenceCore(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException(
                $"Connection string '{ConnectionStringName}' is not configured. "
                + "Set ConnectionStrings__BpBastion (environment variable or user-secrets).");

        services.TryAddSingleton(TimeProvider.System);

        // Scoped like the context: it publishes mapped domain events into the outbox of the same SaveChanges (ADR 0018).
        services.AddScoped<OutboxBridgeInterceptor>();
        // Both hosts: background work asks before it processes health data (ADR 0042).
        services.AddScoped<IHealthConsentReader, HealthConsentReader>();
        services.AddDbContext<BpDbContext>((provider, options) => options
            .UseSqlServer(
                connectionString,
                sql =>
                {
                    sql.MigrationsHistoryTable("__EFMigrationsHistory", BpDbContext.Schema);
                    sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SingleQuery);
                    sql.EnableRetryOnFailure();
                })
            .AddInterceptors(provider.GetRequiredService<OutboxBridgeInterceptor>()));
        return connectionString;
    }

    private static void AddIdentityStores(IServiceCollection services, IConfiguration configuration)
    {
        var auth = configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();
        var errors = auth.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(' ', errors));
        }

        services.AddSingleton(Options.Create(auth));
        services.Configure<PasswordHasherOptions>(o => o.IterationCount = 210_000);
        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = 12;
                o.Password.RequireDigit = false;
                o.Password.RequireLowercase = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireNonAlphanumeric = false;
                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = auth.MaxFailedAttempts;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(auth.LockoutMinutes);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<BpDbContext>()
            .AddTokenProvider<AuthenticatorTokenProvider<ApplicationUser>>(TokenOptions.DefaultAuthenticatorProvider)
            .AddPasswordValidator<BoundedPasswordValidator>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IMfaService, MfaService>();
        services.AddScoped<AdminAccountCommands>();
        services.AddScoped<IHealthConsentService, HealthConsentService>();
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
