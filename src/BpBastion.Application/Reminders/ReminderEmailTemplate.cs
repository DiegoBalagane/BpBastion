using System.Globalization;
using System.Net;
using System.Text;
using BpBastion.Application.Notifications;
using BpBastion.Domain.Measurements;

namespace BpBastion.Application.Reminders;

/// <summary>Polish reminder e-mail (US-6). Carries no measured values; the opt-out is described in the body.</summary>
public static class ReminderEmailTemplate
{
    public static EmailMessage Render(ReminderRecipient recipient, DateOnly localDate, Slot slot)
    {
        ArgumentNullException.ThrowIfNull(recipient);

        var (subjectPart, when) = slot switch
        {
            Slot.Morning => ("poranny", "porannego"),
            Slot.Evening => ("wieczorny", "wieczornego"),
            _ => throw new ArgumentOutOfRangeException(nameof(slot), slot, "Unknown slot."),
        };
        var date = localDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var greeting = string.IsNullOrWhiteSpace(recipient.Name) ? "Dzień dobry," : $"Dzień dobry, {recipient.Name.Trim()},";
        var body = $"Nie widzimy jeszcze zapisanego {when} pomiaru ciśnienia za dzień {date}. "
            + "Jeśli możesz, zmierz ciśnienie zgodnie ze swoim protokołem i zapisz wynik w aplikacji.";
        const string optOut = "Przypomnienia możesz wyłączyć w ustawieniach aplikacji.";

        var text = new StringBuilder()
            .AppendLine(greeting).AppendLine()
            .AppendLine(body).AppendLine()
            .AppendLine(optOut).AppendLine()
            .AppendLine(AlertEmailTemplate.Disclaimer)
            .ToString();
        var html = new StringBuilder()
            .Append("<p>").Append(WebUtility.HtmlEncode(greeting)).Append("</p>")
            .Append("<p>").Append(WebUtility.HtmlEncode(body)).Append("</p>")
            .Append("<p>").Append(WebUtility.HtmlEncode(optOut)).Append("</p>")
            .Append("<p><small>").Append(WebUtility.HtmlEncode(AlertEmailTemplate.Disclaimer)).Append("</small></p>")
            .ToString();

        return new EmailMessage(recipient.Address, recipient.Name, $"BP Bastion: przypomnienie o pomiarze ({subjectPart})", text, html);
    }
}
