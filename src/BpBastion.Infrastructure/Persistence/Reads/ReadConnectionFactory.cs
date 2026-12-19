using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace BpBastion.Infrastructure.Persistence.Reads;

/// <summary>
/// Opens the connection the Dapper read side uses. Scoped: one lazily opened connection per request, returned to
/// the pool when the scope ends. The application name tags the session so that read traffic can be told apart
/// from EF traffic in the engine's own diagnostics (ADR 0014).
/// </summary>
internal interface IReadConnectionFactory
{
    ValueTask<DbConnection> OpenAsync(CancellationToken cancellationToken);
}

internal sealed class ReadConnectionFactory : IReadConnectionFactory, IAsyncDisposable
{
    public const string ApplicationName = "BpBastion.Read";

    private readonly string _connectionString;
    private SqlConnection? _connection;

    public ReadConnectionFactory(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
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

    public ValueTask DisposeAsync() => _connection?.DisposeAsync() ?? ValueTask.CompletedTask;
}
