namespace BpBastion.Infrastructure.Reports;

/// <summary>Section "Reports": doctor report saga (spec 5.4.B, ADR 0022).</summary>
public sealed class ReportOptions
{
    public const string SectionName = "Reports";

    /// <summary>Spec 5.4.B: a report not completed within this time fails with <c>timed_out</c>.</summary>
    public TimeSpan SagaTimeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Longest accepted report range, inclusive of both ends.</summary>
    public int MaxRangeDays { get; set; } = 366;

    /// <summary>
    /// Scheduled redeliveries of the step queues (<c>report-collect</c>, <c>report-render</c>, <c>report-email</c>).
    /// Shorter than the global 1/5/15 min so a persistently failing step faults well inside
    /// <see cref="SagaTimeout"/> and the report fails with the real cause, not with a timeout.
    /// Empty here on purpose (the binder appends to pre-filled lists); see <see cref="ApplyDefaults"/>.
    /// </summary>
    public IReadOnlyList<TimeSpan> StepRedeliveryIntervals { get; set; } = [];

    public static readonly IReadOnlyList<TimeSpan> DefaultStepRedeliveryIntervals =
        [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    public ReportOptions ApplyDefaults()
    {
        if (StepRedeliveryIntervals.Count == 0)
        {
            StepRedeliveryIntervals = DefaultStepRedeliveryIntervals;
        }

        return this;
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (SagaTimeout < TimeSpan.FromSeconds(5) || SagaTimeout > TimeSpan.FromDays(1))
        {
            errors.Add("Reports:SagaTimeout must be 00:00:05-1.00:00:00.");
        }

        if (MaxRangeDays is < 1 or > 1827)
        {
            errors.Add("Reports:MaxRangeDays must be 1-1827.");
        }

        if (StepRedeliveryIntervals.Count is 0 or > 10 || StepRedeliveryIntervals.Any(i => i <= TimeSpan.Zero || i > TimeSpan.FromHours(1)))
        {
            errors.Add("Reports:StepRedeliveryIntervals needs 1-10 positive intervals of at most one hour.");
        }

        return errors;
    }

    /// <summary>Binds, defaults and validates the section; throws on invalid configuration (fail fast at startup).</summary>
    public static ReportOptions Load(Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var options = (Microsoft.Extensions.Configuration.ConfigurationBinder.Get<ReportOptions>(configuration.GetSection(SectionName))
            ?? new ReportOptions()).ApplyDefaults();
        var errors = options.Validate();
        return errors.Count > 0 ? throw new InvalidOperationException(string.Join(' ', errors)) : options;
    }
}
