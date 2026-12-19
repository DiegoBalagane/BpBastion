using BpBastion.Domain.Common;

namespace BpBastion.Application.Analysis;

/// <summary>Stable error codes of the alerts context (ADR 0005 taxonomy).</summary>
public static class AlertErrors
{
    public static readonly Error NotFound = Error.NotFound("alerts.not_found", "The alert was not found.");

    public static readonly Error InvalidStatus = Error.Validation(
        "alerts.invalid_status",
        "The status must be 'open', 'acknowledged' or 'superseded'.");
}
