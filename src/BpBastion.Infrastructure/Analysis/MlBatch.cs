using BpBastion.Application.Analysis;
using BpBastion.Application.Privacy;
using BpBastion.Contracts.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence;
using BpBastion.Infrastructure.Persistence.Reads;
using Dapper;
using MassTransit;

namespace BpBastion.Infrastructure.Analysis;

/// <summary>Settings of the nightly ML.NET batch (section <c>Analysis:Ml:Batch</c>).</summary>
public sealed class MlBatchOptions
{
    public const string SectionName = "Analysis:Ml:Batch";

    /// <summary>Hour of the day (UTC) the batch starts; default 03:00, when a home tracker is quiet.</summary>
    public int HourUtc { get; set; } = 3;

    /// <summary>Commands written per SaveChanges, so a large user base never makes one huge transaction.</summary>
    public int ChunkSize { get; set; } = 200;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (HourUtc is < 0 or > 23)
        {
            errors.Add("Analysis:Ml:Batch:HourUtc must be between 0 and 23.");
        }

        if (ChunkSize is < 1 or > 5000)
        {
            errors.Add("Analysis:Ml:Batch:ChunkSize must be between 1 and 5000.");
        }

        return errors;
    }
}

/// <summary>
/// Eligible users in ONE aggregate over <c>bp.vw_DailyStats</c> (a seek-free scan of the indexed view limited by the
/// date range, grouped by user): at least the minimum number of days with data in the look-back window and at least one
/// day inside the evaluated range. Parameterised, no per-user query (ADR 0025).
/// </summary>
internal sealed class MlBatchCandidates(IReadConnectionFactory connections) : IMlBatchCandidates
{
    private const int CommandTimeoutSeconds = 60;

    private const string Sql = """
        SET NOCOUNT ON;

        SELECT s.UserId
        FROM bp.vw_DailyStats AS s
        WHERE s.LocalDate >= @LookbackFrom AND s.LocalDate <= @RangeTo
          AND EXISTS (SELECT 1 FROM auth.HealthDataConsent AS c
                      WHERE c.UserId = s.UserId AND c.WithdrawnAtUtc IS NULL AND c.Version = @ConsentVersion)
        GROUP BY s.UserId
        HAVING COUNT(*) >= @MinimumDays AND MAX(s.LocalDate) >= @RangeFrom;
        """;

    public async Task<IReadOnlyList<UserId>> FindAsync(
        DateOnly lookbackFrom,
        MlAnalysisRange range,
        int minimumDays,
        CancellationToken cancellationToken)
    {
        var command = new CommandDefinition(
            Sql,
            new
            {
                LookbackFrom = lookbackFrom.ToDateTime(TimeOnly.MinValue),
                RangeFrom = range.From.ToDateTime(TimeOnly.MinValue),
                RangeTo = range.To.ToDateTime(TimeOnly.MinValue),
                MinimumDays = minimumDays,
                ConsentVersion = HealthDataConsentPolicy.CurrentVersion,
            },
            commandTimeout: CommandTimeoutSeconds,
            cancellationToken: cancellationToken);
        var ids = await connections.QueryAsync<Guid>("ml_batch_candidates", command);
        return [.. ids.Select(id => new UserId(id))];
    }
}

/// <summary>
/// Writes <see cref="RunMlAnalysis"/> commands to the bus outbox in chunks: one SaveChanges (one SQL transaction) per
/// chunk, so a crash leaves each chunk either fully queued or not at all, and a re-run only repeats idempotent work.
/// </summary>
internal sealed class MlAnalysisDispatcher(BpDbContext db, IPublishEndpoint publisher, MlBatchOptions options) : IMlAnalysisDispatcher
{
    public async Task<int> EnqueueAsync(
        IReadOnlyList<UserId> users,
        MlAnalysisRange range,
        string trigger,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(users);
        var queued = 0;
        foreach (var chunk in users.Chunk(options.ChunkSize))
        {
            foreach (var user in chunk)
            {
                var id = Guid.CreateVersion7(nowUtc);
                await publisher.Publish(
                    new RunMlAnalysis(id, user.Value, range.From, range.To, trigger),
                    context => context.MessageId = id,
                    cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
            queued += chunk.Length;
        }

        return queued;
    }
}

/// <summary>Api side of <c>POST /api/analysis/run</c>: the command and nothing else goes to the bus outbox.</summary>
internal sealed class AnalysisRequests(BpDbContext db, IPublishEndpoint publisher) : IAnalysisRequests
{
    public async Task EnqueueAsync(Guid requestId, UserId userId, MlAnalysisRange range, CancellationToken cancellationToken)
    {
        await publisher.Publish(
            new RunMlAnalysis(requestId, userId.Value, range.From, range.To, AnalysisTriggers.OnDemand),
            context => context.MessageId = requestId,
            cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }
}
