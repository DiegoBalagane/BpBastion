using System.Data.Common;
using BpBastion.Application.Abstractions;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.Infrastructure.Persistence.Reads;

/// <summary>
/// Opens the connection the Dapper read side uses. Scoped: one lazily opened connection per request, returned to
/// the pool when the scope ends. The application name tags the session so that read traffic can be told apart
/// from EF traffic in the engine's own diagnostics (ADR 0014).
/// </summary>
internal interface IReadConnectionFactory
{
    ValueTask<DbConnection> OpenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Runs a batch and records <c>bp_sql_query_duration_seconds{query}</c> (S11). <paramref name="query"/> is a fixed name
    /// per call site, never derived from input. The time covers execution up to the first result set plus opening the
    /// connection when it was not open yet; the remaining result sets are streamed from the same round trip.
    /// </summary>
    Task<SqlMapper.GridReader> QueryMultipleAsync(string query, CommandDefinition command);

    Task<IEnumerable<T>> QueryAsync<T>(string query, CommandDefinition command);
}

internal sealed class ReadConnectionFactory : IReadConnectionFactory, IAsyncDisposable
{
    public const string ApplicationName = "BpBastion.Read";

    private readonly string _connectionString;
    private readonly IBpMetrics _metrics;
    private readonly TimeProvider _clock;
    private SqlConnection? _connection;

    public ReadConnectionFactory(string connectionString, IBpMetrics metrics, TimeProvider clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _connectionString = new SqlConnectionStringBuilder(connectionString) { ApplicationName = ApplicationName }
            .ConnectionString;
    }

    public async ValueTask<DbConnection> OpenAsync(CancellationToken cancellationToken)
    {
        if (_connection is not null)
        {
            return _connection;
        }

        var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        _connection = connection;
        return connection;
    }

    public static ReadConnectionFactory Create(IServiceProvider services, string connectionString) =>
        new(connectionString, services.GetRequiredService<IBpMetrics>(), services.GetRequiredService<TimeProvider>());

    public async Task<SqlMapper.GridReader> QueryMultipleAsync(string query, CommandDefinition command)
    {
        var start = _clock.GetTimestamp();
        var succeeded = false;
        try
        {
            var connection = await OpenAsync(command.CancellationToken);
            var grid = await connection.QueryMultipleAsync(command);
            succeeded = true;
            return grid;
        }
        finally
        {
            _metrics.SqlQueryExecuted(query, _clock.GetElapsedTime(start), succeeded);
        }
    }

    public async Task<IEnumerable<T>> QueryAsync<T>(string query, CommandDefinition command)
    {
        var start = _clock.GetTimestamp();
        var succeeded = false;
        try
        {
            var connection = await OpenAsync(command.CancellationToken);
            var rows = await connection.QueryAsync<T>(command);
            succeeded = true;
            return rows;
        }
        finally
        {
            _metrics.SqlQueryExecuted(query, _clock.GetElapsedTime(start), succeeded);
        }
    }

    public ValueTask DisposeAsync() => _connection?.DisposeAsync() ?? ValueTask.CompletedTask;
}
