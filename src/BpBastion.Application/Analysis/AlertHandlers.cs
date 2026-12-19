using BpBastion.Application.Abstractions;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Analysis;

/// <summary>US-4: the alert list, newest first, optionally filtered by status.</summary>
public sealed class ListAlertsHandler(IAlertRepository alerts)
{
    /// <summary>Hard cap on one response; paging arrives with the UI session if it is ever needed.</summary>
    public const int MaxAlerts = 200;

    public async Task<Result<IReadOnlyList<AlertView>>> HandleAsync(
        UserId userId,
        string? status,
        CancellationToken cancellationToken)
    {
        if (!TryParseStatus(status, out var parsed))
        {
            return AlertErrors.InvalidStatus;
        }

        return Result.Success(await alerts.ListAsync(userId, parsed, MaxAlerts, cancellationToken));
    }

    private static bool TryParseStatus(string? status, out AlertStatus? parsed)
    {
        parsed = null;
        if (string.IsNullOrEmpty(status))
        {
            return true;
        }

        if (status.Equals("open", StringComparison.OrdinalIgnoreCase))
        {
            parsed = AlertStatus.Open;
            return true;
        }

        if (status.Equals("superseded", StringComparison.OrdinalIgnoreCase))
        {
            parsed = AlertStatus.Superseded;
            return true;
        }

        if (status.Equals("acknowledged", StringComparison.OrdinalIgnoreCase))
        {
            parsed = AlertStatus.Acknowledged;
            return true;
        }

        return false;
    }
}

/// <summary>US-4: acknowledges an alert. Scoped to the owner; a foreign id answers NotFound like a missing one.</summary>
public sealed class AcknowledgeAlertHandler(IAlertRepository alerts, IUnitOfWork unitOfWork, TimeProvider clock)
{
    public async Task<Result<AlertView>> HandleAsync(UserId userId, AlertId id, CancellationToken cancellationToken)
    {
        var alert = await alerts.GetByUserAndIdAsync(userId, id, cancellationToken);
        if (alert is null)
        {
            return AlertErrors.NotFound;
        }

        alert.Acknowledge(clock);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return AlertView.From(alert);
    }
}
