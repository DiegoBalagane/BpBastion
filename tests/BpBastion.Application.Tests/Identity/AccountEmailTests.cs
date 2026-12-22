using BpBastion.Application.Identity;
using BpBastion.Application.Notifications;
using NSubstitute;

namespace BpBastion.Application.Tests.Identity;

public sealed class AccountEmailTests
{
    [Theory]
    [InlineData(AccountEmailKind.EmailConfirmation, "https://bp.example/potwierdz-email#token=abc")]
    [InlineData(AccountEmailKind.EmailChange, "https://bp.example/potwierdz-email#token=abc")]
    [InlineData(AccountEmailKind.PasswordReset, "https://bp.example/nowe-haslo#token=abc")]
    public void TheLink_CarriesTheTokenInTheFragment(AccountEmailKind kind, string link)
    {
        var message = AccountEmailTemplate.Render(
            new AccountEmailDraft(kind, "ala@example.test", "abc"), new Uri("https://bp.example/"));

        message.ToAddress.ShouldBe("ala@example.test");
        message.ToName.ShouldBeNull();
        message.TextBody.ShouldContain(link);
        message.HtmlBody.ShouldContain(link);
        message.Subject.ShouldNotContain("abc");
    }

    [Fact]
    public async Task ARequestThatIsGone_SendsNothing()
    {
        var sender = Substitute.For<INotificationSender>();
        var handler = new SendAccountEmailHandler(
            Substitute.For<IAccountEmailSource>(), sender, new AccountLinkOptions(new Uri("https://bp.example")));

        (await handler.HandleAsync(Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None)).ShouldBeFalse();
        await sender.DidNotReceiveWithAnyArgs().SendAsync(default!, default);
    }
}
