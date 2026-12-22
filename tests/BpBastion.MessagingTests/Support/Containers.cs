using BpBastion.Infrastructure.Persistence;
using Dapper;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;
using Testcontainers.RabbitMq;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace BpBastion.MessagingTests.Support;

[CollectionDefinition(Name)]
public sealed class MessagingSuite : ICollectionFixture<Containers>
{
    public const string Name = "messaging";
}

/// <summary>
/// SQL Server, RabbitMQ and Mailpit for the whole run. The database is migrated once; tests isolate themselves by user
/// and report id. The broker is real only for the tests that need it.
/// </summary>
public sealed class Containers : IAsyncLifetime
{
    public const string RabbitUser = "bp-test";

    // Random per run: no credential lives in the repository.
    public static readonly string RabbitPassword = Guid.NewGuid().ToString("N");

    private readonly MsSqlContainer _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-CU28-GDR1-ubuntu-22.04").Build();

    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder("rabbitmq:4.4.2-management")
        .WithUsername(RabbitUser)
        .WithPassword(RabbitPassword)
        .Build();

    private readonly IContainer _mailpit = new ContainerBuilder("axllent/mailpit:v1.35.1")
        .WithPortBinding(1025, assignRandomHostPort: true)
        .WithPortBinding(8025, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8025).ForPath("/api/v1/messages")))
        .Build();

    public string ConnectionString { get; private set; } = string.Empty;

    public string RabbitHost { get; private set; } = string.Empty;

    public int RabbitPort { get; private set; }

    public int SmtpPort { get; private set; }

    internal Mailpit Mail { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_sql.StartAsync(), _rabbit.StartAsync(), _mailpit.StartAsync());
        var builder = new SqlConnectionStringBuilder(_sql.GetConnectionString()) { InitialCatalog = "BpBastion" };
        // "localhost" can resolve to ::1 first and time out on Windows hosts.
        builder.DataSource = builder.DataSource.Replace("localhost", "127.0.0.1", StringComparison.OrdinalIgnoreCase);
        ConnectionString = builder.ConnectionString;

        var options = new DbContextOptionsBuilder<BpDbContext>()
            .UseSqlServer(ConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", BpDbContext.Schema))
            .Options;
        await using (var db = new BpDbContext(options))
        {
            await db.Database.MigrateAsync();
        }

        RabbitHost = "127.0.0.1";
        RabbitPort = _rabbit.GetMappedPublicPort(5672);
        SmtpPort = _mailpit.GetMappedPublicPort(1025);
        Mail = new Mailpit(new Uri($"http://127.0.0.1:{_mailpit.GetMappedPublicPort(8025)}"));
    }

    public async Task DisposeAsync()
    {
        Mail?.Dispose();
        await Task.WhenAll(_sql.DisposeAsync().AsTask(), _rabbit.DisposeAsync().AsTask(), _mailpit.DisposeAsync().AsTask());
    }

    public async Task<int> ExecuteAsync(string sql, object? parameters = null)
    {
        await using var connection = new SqlConnection(ConnectionString);
        return await connection.ExecuteAsync(sql, parameters);
    }

    public async Task<T> ScalarAsync<T>(string sql, object? parameters = null)
    {
        await using var connection = new SqlConnection(ConnectionString);
        return (await connection.ExecuteScalarAsync<T>(sql, parameters))!;
    }

    public async Task PurgeAsync(string queue)
    {
        if (await QueueDepthAsync(queue) is not null)
        {
            (await _rabbit.ExecAsync(["rabbitmqctl", "purge_queue", queue])).ExitCode.ShouldBe(0);
        }
    }

    /// <summary>Messages (ready and unacknowledged) on a queue of the default vhost; null when the queue does not exist.</summary>
    public async Task<uint?> QueueDepthAsync(string queue)
    {
        var result = await _rabbit.ExecAsync(["rabbitmqctl", "-q", "list_queues", "name", "messages", "--no-table-headers"]);
        foreach (var line in result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('\t');
            if (parts.Length == 2 && parts[0] == queue)
            {
                return uint.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return null;
    }
}
