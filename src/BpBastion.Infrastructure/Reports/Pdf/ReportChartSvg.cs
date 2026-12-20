using System.Globalization;
using System.Text;
using BpBastion.Application.Reports;

namespace BpBastion.Infrastructure.Reports.Pdf;

/// <summary>
/// Daily mean systolic/diastolic chart as a vector SVG that QuestPDF draws into the page (no raster image). Geometry
/// is computed once here and shared with the label layer, so axis texts (set by the PDF library in the Lato font, hence
/// correct Polish characters) land exactly on the drawn ticks. Series differ by colour (Okabe-Ito blue/orange), marker
/// shape (circle/square) and line style, so the chart does not rely on colour alone.
/// </summary>
internal sealed class ReportChartSvg
{
    public const float Width = 535;
    public const float Height = 190;
    public const float Left = 34;
    public const float Right = 10;
    public const float Top = 10;
    public const float Bottom = 22;

    private const string SystolicColor = "#0072B2";
    private const string DiastolicColor = "#D55E00";
    private const string GridColor = "#D9D9D9";
    private const string ThresholdColor = "#7A7A7A";

    private readonly DoctorReportData _data;
    private readonly int _spanDays;

    public ReportChartSvg(DoctorReportData data)
    {
        _data = data;
        _spanDays = Math.Max(1, data.Summary.DaysInRange - 1);
        var thresholds = data.Summary.Thresholds;
        var minDia = data.Days.Count == 0 ? thresholds.NormalDiastolicBelow : (double)data.Days.Min(d => d.Diastolic);
        var maxSys = data.Days.Count == 0 ? thresholds.ElevatedSystolicFrom : (double)data.Days.Max(d => d.Systolic);
        YMin = Math.Floor((Math.Min(minDia, thresholds.NormalDiastolicBelow) - 10) / 10) * 10;
        YMax = Math.Ceiling((Math.Max(maxSys, thresholds.ElevatedSystolicFrom) + 10) / 10) * 10;
        YStep = YMax - YMin > 80 ? 20 : 10;
    }

    public double YMin { get; }

    public double YMax { get; }

    public double YStep { get; }

    public static float PlotWidth => Width - Left - Right;

    public static float PlotHeight => Height - Top - Bottom;

    public float X(DateOnly date)
    {
        var offset = date.DayNumber - _data.Summary.From.DayNumber;
        return Left + (_data.Summary.DaysInRange <= 1 ? PlotWidth / 2 : PlotWidth * offset / _spanDays);
    }

    public float Y(double value) => Top + (float)((YMax - value) / (YMax - YMin)) * PlotHeight;

    public IEnumerable<double> YTicks()
    {
        for (var v = YMin; v <= YMax + 0.001; v += YStep)
        {
            yield return v;
        }
    }

    /// <summary>Roughly six evenly spread date ticks (day offsets are exact calendar days).</summary>
    public IEnumerable<DateOnly> XTicks()
    {
        var days = _data.Summary.DaysInRange;
        var count = Math.Min(6, days);
        for (var i = 0; i < count; i++)
        {
            var offset = count == 1 ? 0 : (int)Math.Round((double)(days - 1) * i / (count - 1));
            yield return _data.Summary.From.AddDays(offset);
        }
    }

    public string Build()
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{Width}\" height=\"{Height}\" viewBox=\"0 0 {Width} {Height}\">");
        sb.Append(CultureInfo.InvariantCulture, $"<rect x=\"0\" y=\"0\" width=\"{Width}\" height=\"{Height}\" fill=\"#FFFFFF\"/>");

        foreach (var tick in YTicks())
        {
            sb.Append(Line(Left, Y(tick), Left + PlotWidth, Y(tick), GridColor, 0.5f));
        }

        sb.Append(Line(Left, Top, Left, Top + PlotHeight, "#999999", 0.8f));
        sb.Append(Line(Left, Top + PlotHeight, Left + PlotWidth, Top + PlotHeight, "#999999", 0.8f));

        // Upper limits of the "elevated" class (BR-5): dashed reference lines for both values.
        var thresholds = _data.Summary.Thresholds;
        sb.Append(Line(Left, Y(thresholds.ElevatedSystolicFrom), Left + PlotWidth, Y(thresholds.ElevatedSystolicFrom), ThresholdColor, 0.8f, "4 3"));
        sb.Append(Line(Left, Y(thresholds.ElevatedDiastolicFrom), Left + PlotWidth, Y(thresholds.ElevatedDiastolicFrom), ThresholdColor, 0.8f, "4 3"));

        var markerRadius = _data.Summary.DaysInRange <= 62 ? 2.6f : _data.Summary.DaysInRange <= 200 ? 1.8f : 1.2f;
        Series(sb, d => (double)d.Systolic, SystolicColor, square: false, markerRadius);
        Series(sb, d => (double)d.Diastolic, DiastolicColor, square: true, markerRadius);

        sb.Append("</svg>");
        return sb.ToString();
    }

    private void Series(StringBuilder sb, Func<ReportDay, double> value, string color, bool square, float r)
    {
        if (_data.Days.Count > 1)
        {
            var points = string.Join(' ', _data.Days.Select(d => string.Create(CultureInfo.InvariantCulture, $"{X(d.Date):F2},{Y(value(d)):F2}")));
            sb.Append(CultureInfo.InvariantCulture, $"<polyline points=\"{points}\" fill=\"none\" stroke=\"{color}\" stroke-width=\"1\" stroke-linejoin=\"round\"/>");
        }

        foreach (var d in _data.Days)
        {
            var x = X(d.Date);
            var y = Y(value(d));

            // The excluded first day (BR-6) is drawn hollow: shown, but not part of the averages.
            var fill = d.IsExcluded ? "#FFFFFF" : color;
            sb.Append(square
                ? string.Create(CultureInfo.InvariantCulture, $"<rect x=\"{x - r:F2}\" y=\"{y - r:F2}\" width=\"{2 * r:F2}\" height=\"{2 * r:F2}\" fill=\"{fill}\" stroke=\"{color}\" stroke-width=\"0.9\"/>")
                : string.Create(CultureInfo.InvariantCulture, $"<circle cx=\"{x:F2}\" cy=\"{y:F2}\" r=\"{r:F2}\" fill=\"{fill}\" stroke=\"{color}\" stroke-width=\"0.9\"/>"));
        }
    }

    public const float SwatchSize = 12;

    /// <summary>Small legend symbol (circle, square or dashed line), drawn like the chart markers.</summary>
    public static string Swatch(string shape, string color, bool filled)
    {
        var fill = filled ? color : "#FFFFFF";
        var body = shape switch
        {
            "circle" => $"<circle cx=\"6\" cy=\"4\" r=\"2.6\" fill=\"{fill}\" stroke=\"{color}\" stroke-width=\"0.9\"/>",
            "square" => $"<rect x=\"3.4\" y=\"1.4\" width=\"5.2\" height=\"5.2\" fill=\"{fill}\" stroke=\"{color}\" stroke-width=\"0.9\"/>",
            _ => $"<line x1=\"0\" y1=\"4\" x2=\"12\" y2=\"4\" stroke=\"{color}\" stroke-width=\"0.9\" stroke-dasharray=\"3 2\"/>",
        };
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"12\" height=\"8\" viewBox=\"0 0 12 8\">{body}</svg>";
    }

    private static string Line(float x1, float y1, float x2, float y2, string color, float width, string? dash = null) =>
        string.Create(CultureInfo.InvariantCulture, $"<line x1=\"{x1:F2}\" y1=\"{y1:F2}\" x2=\"{x2:F2}\" y2=\"{y2:F2}\" stroke=\"{color}\" stroke-width=\"{width}\"")
        + (dash is null ? string.Empty : $" stroke-dasharray=\"{dash}\"") + "/>";
}
