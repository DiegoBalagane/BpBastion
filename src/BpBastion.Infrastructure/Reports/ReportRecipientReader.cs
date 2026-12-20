using BpBastion.Application.Reports;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Reports;

/// <summary>Owner's address and display name from <c>auth.User</c> in one parameterized query.</summary>
internal sealed class ReportRecipientReader(BpDbContext db) : IReportRecipientReader
{
    public async Task<ReportRecipient?> GetAsync(UserId userId, CancellationToken cancellationToken)
    {
        var owner = userId.Value;
        var rows = await db.Database
            .SqlQuery<Row>($"SELECT u.[Email], u.[DisplayName] FROM [auth].[User] AS u WHERE u.[Id] = {owner}")
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var row = rows.SingleOrDefault();
        return row is null || string.IsNullOrWhiteSpace(row.Email) ? null : new ReportRecipient(row.Email, row.DisplayName ?? string.Empty);
    }

    internal sealed record Row(string? Email, string? DisplayName);
}
