namespace BpBastion.Application.Abstractions;

/// <summary>
/// Runs several use cases as one atomic unit: either every save inside <paramref name="work"/> commits or none does.
/// <paramref name="work"/> may run more than once (transient-failure retry), so it must be repeatable.
/// </summary>
public interface ITransactionRunner
{
    Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}
