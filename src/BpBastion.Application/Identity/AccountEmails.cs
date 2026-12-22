using System.Globalization;
using System.Net;
using System.Text;
using BpBastion.Application.Notifications;

namespace BpBastion.Application.Identity;

public enum AccountEmailKind
{
    EmailConfirmation,
    PasswordReset,
    EmailChange,
}

/// <summary>A link to be e-mailed. <paramref name="Token"/> is a secret: never log it.</summary>
public sealed record AccountEmailDraft(AccountEmailKind Kind, string Address, string Token);

/// <summary>Port: turns a pending request into a fresh single-use token.</summary>
public interface IAccountEmailSource
{
    /// <summary><c>null</c> when the request is gone, used or expired (nothing to send).</summary>
    Task<AccountEmailDraft?> PrepareAsync(Guid requestId, Guid userId, CancellationToken cancellationToken);
}

/// <summary>Public address of the web app, the base of every e-mailed link. Never taken from a request header.</summary>
public sealed record AccountLinkOptions(Uri PublicBaseUrl);

public sealed class SendAccountEmailHandler(IAccountEmailSource source, INotificationSender sender, AccountLinkOptions links)
{
    public async Task<bool> HandleAsync(Guid requestId, Guid userId, CancellationToken cancellationToken)
    {
        var draft = await source.PrepareAsync(requestId, userId, cancellationToken);
        if (draft is null)
        {
            return false;
        }

        await sender.SendAsync(AccountEmailTemplate.Render(draft, links.PublicBaseUrl), cancellationToken);
        return true;
    }
}

/// <summary>
/// Polish account e-mails. No display name: the recipient may not be the person who typed it. The token sits in the
/// URL fragment, which browsers do not send to servers, so it stays out of access logs.
/// </summary>
public static class AccountEmailTemplate
{
    public const string ConfirmPath = "potwierdz-email";
    public const string ResetPath = "nowe-haslo";

    public static EmailMessage Render(AccountEmailDraft draft, Uri publicBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(publicBaseUrl);

        var (subject, lead, path) = draft.Kind switch
        {
            AccountEmailKind.EmailConfirmation => (
                "potwierdź adres e-mail",
                "Aby dokończyć zakładanie konta, potwierdź ten adres. Poprosimy przy tym o hasło. Link jest ważny 24 godziny.",
                ConfirmPath),
            AccountEmailKind.EmailChange => (
                "potwierdź nowy adres e-mail",
                "Ten adres podano jako nowy adres konta. Potwierdź go; poprosimy przy tym o hasło. Link jest ważny 24 godziny.",
                ConfirmPath),
            AccountEmailKind.PasswordReset => (
                "nowe hasło",
                "Aby ustawić nowe hasło, otwórz poniższy link. Link jest ważny godzinę i działa tylko raz.",
                ResetPath),
            _ => throw new ArgumentOutOfRangeException(nameof(draft), draft.Kind, "Unknown kind."),
        };

        var link = string.Create(CultureInfo.InvariantCulture, $"{publicBaseUrl.AbsoluteUri.TrimEnd('/')}/{path}#token={draft.Token}");
        const string ignore = "Jeśli to nie Ty, zignoruj tę wiadomość. Nic się nie zmieni.";

        var text = new StringBuilder()
            .AppendLine("Dzień dobry,").AppendLine()
            .AppendLine(lead).AppendLine()
            .AppendLine(link).AppendLine()
            .AppendLine(ignore).AppendLine()
            .AppendLine(AlertEmailTemplate.Disclaimer)
            .ToString();
        var html = new StringBuilder()
            .Append("<p>Dzień dobry,</p>")
            .Append("<p>").Append(WebUtility.HtmlEncode(lead)).Append("</p>")
            .Append("<p><a href=\"").Append(WebUtility.HtmlEncode(link)).Append("\">").Append(WebUtility.HtmlEncode(link)).Append("</a></p>")
            .Append("<p>").Append(WebUtility.HtmlEncode(ignore)).Append("</p>")
            .Append("<p><small>").Append(WebUtility.HtmlEncode(AlertEmailTemplate.Disclaimer)).Append("</small></p>")
            .ToString();

        return new EmailMessage(draft.Address, null, $"BP Bastion: {subject}", text, html);
    }
}
