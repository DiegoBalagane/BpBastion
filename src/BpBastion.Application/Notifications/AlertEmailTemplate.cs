using System.Globalization;
using System.Net;
using System.Text;
using BpBastion.Domain.Analysis;

namespace BpBastion.Application.Notifications;

/// <summary>
/// Polish e-mail for one alert, as plain text and HTML. Culture-independent on purpose (ISO dates, decimal comma) so
/// the output does not depend on host ICU data. Every dynamic value is HTML-encoded. The subject never carries
/// measured values: subjects travel in more places than bodies.
/// </summary>
public static class AlertEmailTemplate
{
    /// <summary>BR-7 text, shown verbatim for every Critical alert whatever the stored explanation says.</summary>
    public const string CriticalAdvice =
        "Skontaktuj się z lekarzem; przy objawach (ból w klatce, duszność, zaburzenia mowy/widzenia) wezwij pomoc 112.";

    /// <summary>Mandatory disclaimer, same wording as the web footer.</summary>
    public const string Disclaimer =
        "Informacje mają charakter orientacyjny. Aplikacja nie jest wyrobem medycznym i nie służy do diagnozy. "
        + "Decyzje zdrowotne konsultuj z lekarzem.";

    private static readonly NumberFormatInfo Polish = new() { NumberDecimalSeparator = "," };

    public static EmailMessage Render(AlertNotificationData alert)
    {
        ArgumentNullException.ThrowIfNull(alert);

        var critical = alert.Severity == AnomalySeverity.Critical;
        var subject = critical
            ? "BP Bastion: ALARM – wartość krytyczna ciśnienia"
            : alert.Severity == AnomalySeverity.Warning
                ? "BP Bastion: ostrzeżenie dotyczące pomiarów"
                : "BP Bastion: informacja o pomiarach";
        var heading = critical ? "Alarm: wartość krytyczna" : alert.Severity == AnomalySeverity.Warning ? "Ostrzeżenie" : "Informacja";
        var greeting = string.IsNullOrWhiteSpace(alert.RecipientName) ? "Dzień dobry," : $"Dzień dobry, {alert.RecipientName.Trim()},";
        var period = alert.WindowFrom == alert.WindowTo
            ? Date(alert.WindowFrom)
            : $"{Date(alert.WindowFrom)} – {Date(alert.WindowTo)}";
        var details = Details(alert);
        const string footer = "To powiadomienie wysłano automatycznie. Zaloguj się do aplikacji (zakładka Alerty), aby je potwierdzić.";

        var text = new StringBuilder()
            .AppendLine(heading.ToUpperInvariant())
            .AppendLine()
            .AppendLine(greeting)
            .AppendLine()
            .AppendLine(alert.Explanation)
            .AppendLine("Okres: " + period);
        foreach (var (label, value) in details)
        {
            text.AppendLine(label + ": " + value);
        }

        if (critical)
        {
            text.AppendLine().AppendLine(CriticalAdvice);
        }

        text.AppendLine().AppendLine(footer).AppendLine().AppendLine("--").AppendLine(Disclaimer);

        var html = new StringBuilder()
            .Append("<!DOCTYPE html><html lang=\"pl\"><head><meta charset=\"utf-8\"><title>")
            .Append(Enc(subject))
            .Append("</title></head><body style=\"margin:0;padding:16px;background:#f4f6f8;font-family:Arial,Helvetica,sans-serif;color:#1b1f23;\">")
            .Append("<div style=\"max-width:560px;margin:0 auto;background:#ffffff;border-radius:8px;padding:24px;\">")
            .Append(critical
                ? "<h1 style=\"margin:0 0 16px;font-size:20px;color:#9b1c1c;\">"
                : "<h1 style=\"margin:0 0 16px;font-size:20px;color:#1b1f23;\">")
            .Append(Enc(heading))
            .Append("</h1><p>").Append(Enc(greeting)).Append("</p><p>").Append(Enc(alert.Explanation)).Append("</p>")
            .Append("<table role=\"presentation\" style=\"border-collapse:collapse;margin:0 0 16px;\">")
            .Append("<tr><td style=\"padding:2px 16px 2px 0;color:#57606a;\">Okres</td><td style=\"padding:2px 0;\">")
            .Append(Enc(period)).Append("</td></tr>");
        foreach (var (label, value) in details)
        {
            html.Append("<tr><td style=\"padding:2px 16px 2px 0;color:#57606a;\">").Append(Enc(label))
                .Append("</td><td style=\"padding:2px 0;\">").Append(Enc(value)).Append("</td></tr>");
        }

        html.Append("</table>");
        if (critical)
        {
            html.Append("<p style=\"padding:12px 16px;border-left:4px solid #9b1c1c;background:#fdf2f2;font-weight:bold;\">")
                .Append(Enc(CriticalAdvice)).Append("</p>");
        }

        html.Append("<p style=\"color:#57606a;\">").Append(Enc(footer)).Append("</p>")
            .Append("<hr style=\"border:0;border-top:1px solid #d0d7de;\">")
            .Append("<p style=\"font-size:12px;color:#57606a;\">").Append(Enc(Disclaimer)).Append("</p>")
            .Append("</div></body></html>");

        return new EmailMessage(
            alert.RecipientAddress,
            string.IsNullOrWhiteSpace(alert.RecipientName) ? null : alert.RecipientName.Trim(),
            subject,
            text.ToString(),
            html.ToString());
    }

    /// <summary>Selected evidence per detector, labelled in Polish. Unknown detectors add nothing beyond the explanation.</summary>
    private static List<(string Label, string Value)> Details(AlertNotificationData alert)
    {
        var e = alert.Evidence;
        var rows = new List<(string, string)>();
        switch (alert.DetectorId)
        {
            case "critical-threshold":
                if (e.TryGetValue("maxSystolic", out var sys) && e.TryGetValue("maxDiastolic", out var dia))
                {
                    rows.Add(("Najwyższy odczyt w sesji", $"{Num(sys)}/{Num(dia)} mmHg"));
                }

                break;
            case "elevated-streak":
                if (e.TryGetValue("meanSystolic", out var ms) && e.TryGetValue("meanDiastolic", out var md))
                {
                    rows.Add(("Średnia w serii sesji", $"{Num(ms)}/{Num(md)} mmHg"));
                }

                break;
            case "jump-vs-baseline":
                if (e.TryGetValue("systolic", out var s) && e.TryGetValue("baselineMean", out var b))
                {
                    rows.Add(("Skurczowe sesji", $"{Num(s)} mmHg"));
                    rows.Add(("Średnia z okresu odniesienia", $"{Num(b)} mmHg"));
                }

                break;
            default:
                break;
        }

        return rows;
    }

    private static string Enc(string value) => WebUtility.HtmlEncode(value);

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Num(decimal value) => value == decimal.Truncate(value)
        ? decimal.Truncate(value).ToString(CultureInfo.InvariantCulture)
        : value.ToString("0.0#", Polish);
}
