using BpBastion.Application.Identity;
using BpBastion.Application.Privacy;
using BpBastion.Application.Tests.Fakes;
using BpBastion.Domain.Common;
using NSubstitute;

namespace BpBastion.Application.Tests.Privacy;

public class DeleteAccountHandlerTests
{
    private readonly List<string> _log = [];
    private readonly IAccountService _accounts = Substitute.For<IAccountService>();
    private readonly IUserDataEraser _eraser = Substitute.For<IUserDataEraser>();
    private readonly InlineTransactionRunner _transactions = new();

    public DeleteAccountHandlerTests()
    {
        _accounts.ConfirmPasswordAsync(default, default!, default).ReturnsForAnyArgs(Result.Success());
        _accounts.When(a => a.DeleteAccountAsync(Arg.Any<UserId>(), Arg.Any<CancellationToken>())).Do(_ => _log.Add("delete-account"));
        _eraser.When(e => e.EraseAsync(Arg.Any<UserId>(), Arg.Any<CancellationToken>())).Do(_ => _log.Add("erase-data"));
    }

    private DeleteAccountHandler Handler() => new(_accounts, _eraser, _transactions);

    [Fact]
    public async Task WrongPassword_FailsAndErasesNothing()
    {
        _accounts.ConfirmPasswordAsync(default, default!, default).ReturnsForAnyArgs(AccountErrors.InvalidCredentials);

        var result = await Handler().HandleAsync(TestUsers.Owner, "wrong", CancellationToken.None);

        result.Error.ShouldBe(AccountErrors.InvalidCredentials);
        _log.ShouldBeEmpty();
        _transactions.Runs.ShouldBe(0);
    }

    [Fact]
    public async Task CorrectPassword_ErasesDataBeforeTheAccountInsideOneTransaction()
    {
        var result = await Handler().HandleAsync(TestUsers.Owner, "correct", CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _log.ShouldBe(["erase-data", "delete-account"]); // data first: the account row owns the foreign keys
        _transactions.Runs.ShouldBe(1);
        await _eraser.Received(1).EraseAsync(TestUsers.Owner, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnlyTheCallersPasswordIsChecked()
    {
        await Handler().HandleAsync(TestUsers.Owner, "correct", CancellationToken.None);

        await _accounts.Received(1).ConfirmPasswordAsync(TestUsers.Owner, "correct", Arg.Any<CancellationToken>());
        await _accounts.DidNotReceive().ConfirmPasswordAsync(TestUsers.Stranger, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
