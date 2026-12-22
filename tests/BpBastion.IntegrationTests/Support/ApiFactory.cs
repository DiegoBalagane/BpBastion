using System.Security.Cryptography;
using BpBastion.Infrastructure.Persistence;
using MassTransit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BpBastion.IntegrationTests.Support;

/// <summary>
/// The real Api on the shared SQL Server. RabbitMQ is not the subject here, so the bus is MassTransit in-memory; the
/// EF bus outbox stays (integration events are still written with the aggregate) with its delivery service off, which
/// keeps the rows in <c>bp.OutboxMessage</c> where tests can see them.
/// </summary>
internal sealed class ApiFactory(
    string connectionString,
    string storageRoot,
    string environment = "Testing",
    IReadOnlyDictionary<string, string?>? overrides = null) : WebApplicationFactory<Program>
{
    // Random per run: no key lives in the repository.
    private static readonly string SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public string StorageRoot { get; } = storageRoot;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:BpBastion"] = connectionString,
            ["Messaging:RabbitMq:Username"] = "unused",
            ["Messaging:RabbitMq:Password"] = "unused",
            ["Jwt:Issuer"] = "bpbastion-tests",
            ["Jwt:Audience"] = "bpbastion-tests",
            ["Jwt:SigningKey"] = SigningKey,
            ["Reports:Storage:RootPath"] = StorageRoot,
            ["Hosting:RedirectToHttps"] = "false",
            ["Database:MigrateOnStartup"] = "false",
            ["Registration:Enabled"] = "true",
            ["RateLimiting:Writes:PermitLimit"] = "100000",
            ["RateLimiting:Auth:PermitLimit"] = "100000",
            ["RateLimiting:AnalysisRun:PermitLimit"] = "100000",
            ["RateLimiting:Reads:PermitLimit"] = "100000",
            ["RateLimiting:Export:PermitLimit"] = "100000",
            ["Serilog:MinimumLevel:Default"] = "Warning",
            ["Telemetry:Otlp:Endpoint"] = string.Empty,
        };
        foreach (var (key, value) in overrides ?? new Dictionary<string, string?>())
        {
            settings[key] = value;
        }

        builder.UseEnvironment(environment);
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.AddMassTransitTestHarness(bus => bus.AddEntityFrameworkOutbox<BpDbContext>(outbox =>
            {
                outbox.UseSqlServer();
                outbox.DisableInboxCleanupService();
                outbox.UseBusOutbox(o => o.DisableDeliveryService());
            }));

            // The harness replaces the bus, but the delivery service of the production registration would stay.
            var delivery = services
                .Where(d => d.ServiceType == typeof(IHostedService)
                    && d.ImplementationType?.Name.StartsWith("BusOutboxDeliveryService", StringComparison.Ordinal) == true)
                .ToList();
            foreach (var descriptor in delivery)
            {
                services.Remove(descriptor);
            }
        });
    }

    /// <summary>An HTTPS client without cookie handling: the refresh cookie is passed by hand where a test needs it.</summary>
    public HttpClient CreateApiClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
        AllowAutoRedirect = false,
    });
}
