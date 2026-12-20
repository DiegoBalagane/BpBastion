using BpBastion.Domain.Analysis;
using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Transforms.TimeSeries;

namespace BpBastion.Infrastructure.Analysis;

/// <summary>
/// ML.NET adapter of <see cref="IStreamScorer"/> (ADR 0025). Stateless and registered as a singleton: every call
/// creates its own <see cref="MLContext"/> (the context, its catalogs and the fitted transformers are not shared
/// between threads or consumer invocations) and the fixed seed makes a run reproducible.
/// </summary>
internal sealed class MlNetStreamScorer : IStreamScorer
{
    private const int Seed = 1;

    public IReadOnlyList<StreamScore> DetectSpikes(IReadOnlyList<double> values, double confidence, int pValueHistoryLength)
    {
        ArgumentNullException.ThrowIfNull(values);
        var ml = new MLContext(Seed);
        var data = ml.Data.LoadFromEnumerable(ToPoints(values));
        var transformed = ml.Transforms
            .DetectIidSpike(nameof(SpikeOutput.Output), nameof(Point.Value), confidence, pValueHistoryLength, AnomalySide.Positive)
            .Fit(data)
            .Transform(data);
        return [.. ml.Data.CreateEnumerable<SpikeOutput>(transformed, reuseRowObject: false)
            .Select(o => new StreamScore(o.Output[0] > 0, o.Output[1], o.Output[2]))];
    }

    public IReadOnlyList<StreamScore> DetectChangePoints(IReadOnlyList<double> values, double confidence, int changeHistoryLength)
    {
        ArgumentNullException.ThrowIfNull(values);
        var ml = new MLContext(Seed);
        var data = ml.Data.LoadFromEnumerable(ToPoints(values));

        // Mixture martingale: the best detection/false-alarm balance of the options compared in ADR 0025.
        var transformed = ml.Transforms
            .DetectIidChangePoint(nameof(ChangePointOutput.Output), nameof(Point.Value), confidence, changeHistoryLength, MartingaleType.Mixture)
            .Fit(data)
            .Transform(data);
        return [.. ml.Data.CreateEnumerable<ChangePointOutput>(transformed, reuseRowObject: false)
            .Select(o => new StreamScore(o.Output[0] > 0, o.Output[1], o.Output[2]))];
    }

    private static IEnumerable<Point> ToPoints(IReadOnlyList<double> values) =>
        values.Select(v => new Point { Value = (float)v });

    private sealed class Point
    {
        public float Value { get; set; }
    }

    // Output vectors: [alert, raw score, p-value] for spikes, plus the martingale value for change points.
    private sealed class SpikeOutput
    {
        [VectorType(3)]
        public double[] Output { get; set; } = [];
    }

    private sealed class ChangePointOutput
    {
        [VectorType(4)]
        public double[] Output { get; set; } = [];
    }
}
