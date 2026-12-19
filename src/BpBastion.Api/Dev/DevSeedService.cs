using BpBastion.Application.Abstractions;
using BpBastion.Application.Analysis;
using BpBastion.Application.Measurements;
using BpBastion.Application.Settings;
using BpBastion.Domain.Common;
using BpBastion.SeedGenerator;

namespace BpBastion.Api.Dev;

internal sealed record DevSeedResult(
    string Scenario,
    Guid UserId,
    DateOnly From,
    DateOnly To,
    int DaysReplaced,
    int ReadingsWritten,
    int AlertsRaised);

/// <summary>
/// Development-only (US-9): replaces one user's measurements with a generated scenario. The data goes through
/// the real <see cref="RecordReadingHandler"/> so domain rules (BR-1..BR-4) and any listeners run as for real
/// input; the delete and every insert share one transaction, so a failure leaves the previous data intact.
/// </summary>
internal sealed class DevSeedService(
    ITransactionRunner transactions,
    IMeasurementDataPurger purger,
    RecordReadingHandler recordReading,
    RunAnalysisHandler runAnalysis,
    AnalysisGate analysisGate,
    IUserSettingsReader settingsReader,
    TimeProvider clock)
{
    public async Task<DevSeedResult> ReplaceAsync(UserId userId, SeedScenario scenario, CancellationToken cancellationToken)
    {
        // The series ends yesterday in the user's zone: today's reading would be stamped "now" and BR-4 forbids the future.
        var settings = await settingsReader.GetAsync(userId, cancellationToken);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), settings.ResolveTimeZone()).DateTime);
        var lastDay = today.AddDays(-1);
        var readings = ScenarioGenerator.Generate(scenario, lastDay);

        var firstDay = lastDay.AddDays(-(ScenarioGenerator.Days - 1));

        // The in-process analysis reads on its own connection and would wait on the uncommitted rows, so it is
        // suspended for the transaction; the whole series is analysed once after the commit.
        int replaced;
        using (analysisGate.Suspend())
        {
            replaced = await transactions.ExecuteAsync(
                async ct =>
                {
                    var removed = await purger.DeleteAllAsync(userId, ct);
                    foreach (var reading in readings)
                    {
                        var result = await recordReading.HandleAsync(
                            new RecordReadingCommand(
                                userId, reading.Date, reading.Slot, reading.Systolic, reading.Diastolic, reading.Pulse, null),
                            ct);
                        if (result.IsFailure)
                        {
                            // A generator bug, not user input: abort so the transaction rolls back. Codes carry no values.
                            throw new InvalidOperationException($"Seeding failed with '{result.Error.Code}'.");
                        }
                    }

                    return removed;
                },
                cancellationToken);
        }

        var analysis = await runAnalysis.HandleAsync(userId, firstDay, lastDay, cancellationToken);

        return new DevSeedResult(
            SeedScenarioNames.Format(scenario),
            userId.Value,
            firstDay,
            lastDay,
            replaced,
            readings.Count,
            analysis.NewAlerts);
    }
}
