using BpBastion.Api.Dev;
using BpBastion.Application.Identity;
using BpBastion.Application.Privacy;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Identity;
using BpBastion.SeedGenerator;
using Microsoft.AspNetCore.Identity;

namespace BpBastion.Api.SingleProcess;

/// <summary>
/// Prepares the demo accounts with synthetic data: registration stays closed and no confirmation e-mail can be sent.
/// Runs only when <c>Demo:AccountPassword</c> is set. An account is confirmed last, so an interrupted run is repeated.
/// </summary>
internal sealed partial class DemoAccountSeeder(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    ILogger<DemoAccountSeeder> logger) : BackgroundService
{
    private static readonly (string Email, SeedScenario Scenario)[] Accounts =
    [
        ("demo-stable@example.test", SeedScenario.Stable),
        ("demo-spike@example.test", SeedScenario.SingleSpike),
        ("demo-trend@example.test", SeedScenario.RisingTrend),
    ];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var password = configuration["Demo:AccountPassword"];
        if (string.IsNullOrEmpty(password))
        {
            return;
        }

        foreach (var (email, scenario) in Accounts)
        {
            Guid userId;
            await using (var scope = scopes.CreateAsyncScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = await users.FindByEmailAsync(email);
                if (user is { EmailConfirmed: true })
                {
                    continue;
                }

                if (user is null)
                {
                    var accounts = scope.ServiceProvider.GetRequiredService<IAccountService>();
                    var result = await accounts.RegisterAsync(
                        email, "Demo", password, HealthDataConsentPolicy.CurrentVersion, stoppingToken);
                    user = result.IsSuccess ? await users.FindByEmailAsync(email) : null;
                    if (user is null)
                    {
                        LogNotCreated(scenario, result.IsFailure ? result.Error.Code : "not_found");
                        continue;
                    }
                }

                userId = user.Id;
            }

            await using (var scope = scopes.CreateAsyncScope())
            {
                var seed = scope.ServiceProvider.GetRequiredService<DevSeedService>();
                await seed.ReplaceAsync(new UserId(userId), scenario, stoppingToken);
            }

            await using (var scope = scopes.CreateAsyncScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = await users.FindByIdAsync(userId.ToString());
                if (user is not null)
                {
                    user.EmailConfirmed = true;
                    await users.UpdateAsync(user);
                    LogPrepared(scenario, userId);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Demo account for {Scenario} was not created: {Code}")]
    private partial void LogNotCreated(SeedScenario scenario, string code);

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo account for {Scenario} is ready, user {UserId}")]
    private partial void LogPrepared(SeedScenario scenario, Guid userId);
}
