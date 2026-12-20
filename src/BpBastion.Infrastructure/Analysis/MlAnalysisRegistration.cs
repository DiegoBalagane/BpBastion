using BpBastion.Application.Analysis;
using BpBastion.Domain.Analysis;
using BpBastion.Infrastructure.Persistence;
using BpBastion.Infrastructure.Persistence.Reads;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BpBastion.Infrastructure.Analysis;

public static class MlAnalysisRegistration
{
    /// <summary>
    /// Api: validated analysis options plus the port that queues an on-demand run. The Api never runs a detector of this
    /// family, so ML.NET is not touched in that process (ADR 0025).
    /// </summary>
    public static IServiceCollection AddMlAnalysisRequests(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IAnalysisRequests, AnalysisRequests>();
        return services;
    }

    /// <summary>
    /// Worker: options, the ML.NET scorer, the two detectors wired into their own <see cref="AnalysisService"/> (the
    /// Worker has no synchronous detectors), the repositories they need and the batch use case.
    /// </summary>
    public static IServiceCollection AddMlAnalysis(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = configuration.GetSection(AnalysisOptions.SectionName).Get<AnalysisOptions>() ?? new AnalysisOptions();
        var batch = configuration.GetSection(MlBatchOptions.SectionName).Get<MlBatchOptions>() ?? new MlBatchOptions();
        var errors = options.Validate().Concat(batch.Validate()).ToList();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(' ', errors));
        }

        var connectionString = configuration.GetConnectionString(DependencyInjection.ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{DependencyInjection.ConnectionStringName}' is not configured.");

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(options);
        services.AddSingleton(batch);
        services.AddSingleton<IStreamScorer, MlNetStreamScorer>();
        services.AddScoped<IReadConnectionFactory>(sp => ReadConnectionFactory.Create(sp, connectionString));
        services.AddScoped<IMeasurementHistory, MeasurementHistory>();
        services.AddScoped<IAlertRepository, AlertRepository>();
        services.AddScoped(sp => new AnalysisService(
            sp.GetRequiredService<IMeasurementHistory>(),
            [
                new MlSpikeDetector(options.Ml, sp.GetRequiredService<IStreamScorer>()),
                new MlChangePointDetector(options.Ml, sp.GetRequiredService<IStreamScorer>()),
            ],
            options.Ml.ContextDays,
            sp.GetRequiredService<TimeProvider>()));
        services.AddScoped<RunAnalysisHandler>();
        services.AddScoped<IMlBatchCandidates, MlBatchCandidates>();
        services.AddScoped<IMlAnalysisDispatcher, MlAnalysisDispatcher>();
        services.AddScoped<EnqueueMlAnalysisBatchHandler>();
        return services;
    }
}
