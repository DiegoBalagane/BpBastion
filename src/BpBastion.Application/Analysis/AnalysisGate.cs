namespace BpBastion.Application.Analysis;

/// <summary>
/// Scoped switch for the in-process analysis listeners. A bulk writer (the dev seed) suspends it while its
/// transaction is open — the analysis reads on its own connection and would wait on the uncommitted rows — and
/// runs the analysis itself after the commit.
/// </summary>
public sealed class AnalysisGate
{
    private int _suspensions;

    public bool IsSuspended => _suspensions > 0;

    public IDisposable Suspend()
    {
        _suspensions++;
        return new Resume(this);
    }

    private sealed class Resume(AnalysisGate gate) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            gate._suspensions--;
        }
    }
}
