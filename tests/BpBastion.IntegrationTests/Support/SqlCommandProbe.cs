using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace BpBastion.IntegrationTests.Support;

/// <summary>
/// Sees every command SqlClient executes in this process, whether EF Core or Dapper issued it, through the driver's
/// diagnostic events. Tests in the suite run one at a time, so what it records belongs to the request under test.
/// </summary>
internal sealed class SqlCommandProbe : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private readonly List<SqlCommand> _commands = [];
    private readonly List<IDisposable> _subscriptions = [];
    private readonly IDisposable _all;

    public SqlCommandProbe() => _all = DiagnosticListener.AllListeners.Subscribe(this);

    /// <summary>Detached copies (text and parameters) of the commands, in execution order.</summary>
    public IReadOnlyList<SqlCommand> Commands
    {
        get
        {
            lock (_commands)
            {
                return [.. _commands];
            }
        }
    }

    public void OnNext(DiagnosticListener value)
    {
        if (value.Name == "SqlClientDiagnosticListener")
        {
            _subscriptions.Add(value.Subscribe(this));
        }
    }

    public void OnNext(KeyValuePair<string, object?> value)
    {
        if (value.Key != "Microsoft.Data.SqlClient.WriteCommandBefore" || value.Value is null)
        {
            return;
        }

        var command = value.Value.GetType().GetProperty("Command")?.GetValue(value.Value) as SqlCommand
            ?? throw new InvalidOperationException("SqlClient's diagnostic payload no longer exposes the command.");
        lock (_commands)
        {
            _commands.Add(command.Clone());
        }
    }

    public void OnCompleted()
    {
    }

    public void OnError(Exception error)
    {
    }

    public void Dispose()
    {
        _all.Dispose();
        _subscriptions.ForEach(s => s.Dispose());
    }
}
