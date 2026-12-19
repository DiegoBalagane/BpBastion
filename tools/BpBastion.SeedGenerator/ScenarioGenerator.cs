using BpBastion.Domain.Measurements;
using BpBastion.Domain.Settings;

namespace BpBastion.SeedGenerator;

/// <summary>
/// Pure, deterministic generator of synthetic home blood-pressure series (US-9, SPEC section 6).
/// The same (scenario, last day, seed) always yields the same readings; there is no I/O, clock or global state.
/// </summary>
public static class ScenarioGenerator
{
    public const int Days = 90;

    public const int ReadingsPerSession = 2;

    public const int DefaultSeed = 20260101;

    // Scenario anchors, as day indexes 0..89 counted from the first day of the series.
    public const int SpikeDay = 62;

    public const int LevelShiftDay = 45;

    public const int CriticalDay = 70;

    /// <summary>Whole days that missing-days always leaves out (a gap), on top of random omissions.</summary>
    public static readonly (int First, int Last) MissingGap = (30, 34);

    private const double MissingDayProbability = 0.08;

    private const double MissingSessionProbability = 0.07;

    // Ordinary scenarios stay clear of the BR-7 critical thresholds and keep a believable pulse pressure.
    private const int NormalSystolicMax = 175;
    private const int NormalSystolicMin = 90;
    private const int NormalDiastolicMax = 105;
    private const int NormalDiastolicMin = 50;
    private const int MinPulsePressure = 25;

    private static readonly Slot[] Slots = [Slot.Morning, Slot.Evening];

    /// <param name="scenario">Scenario to generate.</param>
    /// <param name="lastDay">Local date of the final day (day 89); the series covers the 90 days ending there.</param>
    /// <param name="seed">Base seed; combined with the scenario name so scenarios do not share a stream.</param>
    public static IReadOnlyList<SeedReading> Generate(SeedScenario scenario, DateOnly lastDay, int seed = DefaultSeed)
    {
        var rng = new SeedRandom((ulong)(uint)seed ^ SeedRandom.HashName(SeedScenarioNames.Format(scenario)));
        var firstDay = lastDay.AddDays(-(Days - 1));
        var readings = new List<SeedReading>(Days * Slots.Length * ReadingsPerSession);

        for (var day = 0; day < Days; day++)
        {
            var date = firstDay.AddDays(day);
            var profile = ProfileFor(scenario, day);

            // Draw order is fixed and independent of what is omitted, so changing one rule never shifts the rest.
            var dayMissing = rng.NextDouble();
            var daySystolicNoise = rng.NextGaussian(profile.DaySystolicSd);
            var dayDiastolicNoise = (0.5 * daySystolicNoise) + rng.NextGaussian(profile.DayDiastolicSd);

            foreach (var slot in Slots)
            {
                var sessionMissing = rng.NextDouble();
                var sessionSystolicNoise = rng.NextGaussian(profile.SessionSd);
                var sessionDiastolicNoise = rng.NextGaussian(profile.SessionSd * 0.6);
                var jitterMinutes = rng.NextInt(0, 25);
                var sessionPulseNoise = rng.NextGaussian(3);

                var omitted = scenario == SeedScenario.MissingDays
                    && ((day >= MissingGap.First && day <= MissingGap.Last)
                        || dayMissing < MissingDayProbability
                        || sessionMissing < MissingSessionProbability);

                var spike = scenario == SeedScenario.SingleSpike && day == SpikeDay && slot == Slot.Morning;
                var critical = scenario == SeedScenario.CriticalReading && day == CriticalDay && slot == Slot.Evening;

                for (var r = 0; r < ReadingsPerSession; r++)
                {
                    var systolicNoise = rng.NextGaussian(profile.ReadingSd);
                    var diastolicNoise = rng.NextGaussian(profile.ReadingSd * 0.6);
                    var pulseNoise = rng.NextGaussian(3);

                    if (omitted)
                    {
                        continue;
                    }

                    var slotShift = slot == Slot.Morning ? MorningShift : EveningShift;
                    var systolic = profile.Systolic + daySystolicNoise + slotShift.Systolic + sessionSystolicNoise + systolicNoise;
                    var diastolic = profile.Diastolic + dayDiastolicNoise + slotShift.Diastolic + sessionDiastolicNoise + diastolicNoise;
                    var pulse = 66 + (slot == Slot.Morning ? -1 : 2) + sessionPulseNoise + pulseNoise;

                    if (spike)
                    {
                        systolic += 38;
                        diastolic += 20;
                        pulse += 8;
                    }

                    var (sys, dia) = critical
                        ? CriticalPair(r, systolicNoise, diastolicNoise)
                        : Constrain(systolic, diastolic);
                    pulse = critical ? pulse + 10 : pulse;

                    var time = (slot == Slot.Morning ? new TimeOnly(7, 0) : new TimeOnly(20, 0))
                        .AddMinutes(jitterMinutes + (r * 3));
                    readings.Add(new SeedReading(
                        date,
                        slot,
                        time,
                        sys,
                        dia,
                        (int)Math.Clamp(Math.Round(pulse, MidpointRounding.AwayFromZero), 48, 100)));
                }
            }
        }

        // Output order is part of the contract: date, then slot, then reading order within the session.
        return readings;
    }

    private static readonly (double Systolic, double Diastolic) MorningShift = (3, 1);

    private static readonly (double Systolic, double Diastolic) EveningShift = (-1, 0);

    /// <summary>
    /// The critical session: a first reading at or above the BR-7 default (SBP 180 / DBP 110) and a lower re-measure
    /// below it. Values stay inside the BR-1 plausible ranges.
    /// </summary>
    private static (int Systolic, int Diastolic) CriticalPair(int readingIndex, double systolicNoise, double diastolicNoise)
    {
        var critical = ThresholdProfile.Default;
        var noiseS = (int)Math.Clamp(Math.Round(systolicNoise), -3, 3);
        var noiseD = (int)Math.Clamp(Math.Round(diastolicNoise), -3, 3);

        return readingIndex == 0
            ? (critical.CriticalSystolicFrom + 6 + Math.Abs(noiseS), critical.CriticalDiastolicFrom + 2 + noiseD)
            : (critical.CriticalSystolicFrom - 4 + noiseS, critical.CriticalDiastolicFrom - 4 + noiseD);
    }

    private static (int Systolic, int Diastolic) Constrain(double systolic, double diastolic)
    {
        var dia = (int)Math.Clamp(Math.Round(diastolic, MidpointRounding.AwayFromZero), NormalDiastolicMin, NormalDiastolicMax);
        var sys = (int)Math.Clamp(Math.Round(systolic, MidpointRounding.AwayFromZero), NormalSystolicMin, NormalSystolicMax);
        sys = Math.Max(sys, dia + MinPulsePressure);

        // BR-1 holds by construction; assert it so a future constant change cannot silently break the seed.
        if (sys is < PlausibleRanges.SystolicMin or > PlausibleRanges.SystolicMax
            || dia is < PlausibleRanges.DiastolicMin or > PlausibleRanges.DiastolicMax)
        {
            throw new InvalidOperationException("Generated values left the BR-1 plausible ranges.");
        }

        return (sys, dia);
    }

    private static Profile ProfileFor(SeedScenario scenario, int day) => scenario switch
    {
        SeedScenario.RisingTrend => new Profile(
            120 + (28.0 * day / (Days - 1)), 76 + (16.0 * day / (Days - 1)), 3, 2, 2, 3),
        SeedScenario.LevelShift => day < LevelShiftDay
            ? new Profile(121, 76, 3, 2, 2, 3)
            : new Profile(143, 90, 3, 2, 2, 3),
        SeedScenario.HighVariability => new Profile(126, 80, 11, 7, 4, 4),
        // stable, single-spike, missing-days and critical-reading share the calm baseline.
        _ => new Profile(122, 77, 3, 2, 2, 3),
    };

    /// <summary>Expected level (mmHg) and the standard deviations of the three noise layers.</summary>
    private readonly record struct Profile(
        double Systolic,
        double Diastolic,
        double DaySystolicSd,
        double DayDiastolicSd,
        double SessionSd,
        double ReadingSd);
}
