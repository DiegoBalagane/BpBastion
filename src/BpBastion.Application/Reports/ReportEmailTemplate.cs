using System.Net;
using System.Text;
using BpBastion.Application.Notifications;

namespace BpBastion.Application.Reports;

/// <summary>Polish e-mail that carries the report PDF. No measured values in the body or the subject; the PDF is the product.</summary>
public static class ReportEmailTemplate
{
    public static EmailMessage Render(ReportRecipient recipient, DateOnly from, DateOnly to, EmailAttachment pdf)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        ArgumentNullException.ThrowIfNull(pdf);

        var period = from == to ? Date(from) : $"{Date(from)} – {Date(to)}";
        var greeting = string.IsNullOrWhiteSpace(recipient.Name) ? "Dzień dobry," : $"Dzień dobry, {recipient.Name.Trim()},";
        var body = $"W załączniku znajduje się raport z pomiarów ciśnienia za okres {period}, który możesz pokazać lekarzowi. "
            + "Raport jest też dostępny do pobrania w aplikacji.";

        var text = new StringBuilder()
            .AppendLine(greeting).AppendLine()
            .AppendLine(body).AppendLine()
            .AppendLine(AlertEmailTemplate.Disclaimer)
            .ToString();
        var html = new StringBuilder()
            .Append("<p>").Append(WebUtility.HtmlEncode(greeting)).Append("</p>")
            .Append("<p>").Append(WebUtility.HtmlEncode(body)).Append("</p>")
            .Append("<p><small>").Append(WebUtility.HtmlEncode(AlertEmailTemplate.Disclaimer)).Append("</small></p>")
            .ToString();

        return new EmailMessage(recipient.Address, recipient.Name, "BP Bastion: raport dla lekarza", text, html, [pdf]);

        static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }
}
