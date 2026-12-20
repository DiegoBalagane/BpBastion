using BpBastion.Application.Reminders;
using BpBastion.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Reminders;

/// <summary>
/// Fills <c>bp.TimeZoneMap</c> from .NET's ICU-backed IANA to Windows conversion (CLDR data) for every zone in use.
/// SQL Server's <c>AT TIME ZONE</c> takes Windows names only (<c>sys.time_zone_info</c>); ADR 0024 explains why the
/// map is data kept in step at runtime rather than a hand-written list or a column on the settings aggregate.
/// The steady state costs one query that returns no rows.
/// </summary>
internal sealed class TimeZoneCatalog(BpDbContext db, UnmappedZoneMemory reported) : ITimeZoneCatalog
{
    public async Task<IReadOnlyList<string>> EnsureMappedAsync(string defaultZoneId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultZoneId);

        // Distinct zones that are in use and not mapped yet: a handful of rows at most (zones, not users).
        var defaultZone = defaultZoneId;
        var missing = await db.Database
            .SqlQuery<string>($"""
                SELECT s.[TimeZoneId] AS [Value]
                FROM [bp].[UserSettings] AS s
                WHERE NOT EXISTS (SELECT 1 FROM [bp].[TimeZoneMap] AS m WHERE m.[IanaId] = s.[TimeZoneId])
                UNION
                SELECT {defaultZone}
                WHERE NOT EXISTS (SELECT 1 FROM [bp].[TimeZoneMap] AS m WHERE m.[IanaId] = {defaultZone})
                """)
            .ToListAsync(cancellationToken);
        if (missing.Count == 0)
        {
            return [];
        }

        var known = (await db.Database
                .SqlQuery<string>($"SELECT [name] AS [Value] FROM sys.time_zone_info")
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var unmapped = new List<string>();
        foreach (var iana in missing)
        {
            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(iana, out var windowsId) && known.Contains(windowsId))
            {
                // Idempotent insert: a second Worker instance mapping the same zone is not an error.
                var zone = iana;
                var windows = windowsId;
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO [bp].[TimeZoneMap] ([IanaId], [WindowsId])
                    SELECT {zone}, {windows}
                    WHERE NOT EXISTS (SELECT 1 FROM [bp].[TimeZoneMap] WHERE [IanaId] = {zone})
                    """, cancellationToken);
            }
            else
            {
                unmapped.Add(iana);
            }
        }

        // Reported once per process: the same zone is found again every minute and must not flood the log.
        return unmapped.Where(reported.TryReport).ToList();
    }
}

/// <summary>Zone ids already reported as unmappable by this process, so each is logged once (singleton).</summary>
internal sealed class UnmappedZoneMemory
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _reported = new(StringComparer.Ordinal);

    /// <returns>True the first time <paramref name="zoneId"/> is reported.</returns>
    public bool TryReport(string zoneId) => _reported.TryAdd(zoneId, 0);
}
