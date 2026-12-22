using System.Text.Json;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Privacy;

/// <summary>US-8 / GDPR art. 15 and 20: everything the system holds about one user, as JSON.</summary>
public interface IUserDataExporter
{
    /// <summary>
    /// Streams the document into <paramref name="writer"/> section by section; nothing is materialised as a whole.
    /// Every per-user table must be covered (see docs/privacy.md).
    /// </summary>
    Task WriteAsync(UserId userId, Utf8JsonWriter writer, CancellationToken cancellationToken);
}

/// <summary>
/// US-8 / GDPR art. 17: hard delete of all per-user rows outside the identity store, including the revision
/// history of readings. Must run inside the caller's transaction. Every per-user table must be covered.
/// </summary>
public interface IUserDataEraser
{
    Task EraseAsync(UserId userId, CancellationToken cancellationToken);
}
