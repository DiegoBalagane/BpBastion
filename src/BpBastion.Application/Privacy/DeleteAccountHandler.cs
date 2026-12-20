using BpBastion.Application.Abstractions;
using BpBastion.Application.Identity;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Privacy;

/// <summary>
/// DELETE /api/me: requires the password again, then erases the user's data and account in one transaction.
/// The password check runs first and outside the transaction so that failed attempts still count towards the lockout.
/// </summary>
public sealed class DeleteAccountHandler(
    IAccountService accounts,
    IUserDataEraser eraser,
    ITransactionRunner transactions)
{
    public async Task<Result> HandleAsync(UserId userId, string password, CancellationToken cancellationToken)
    {
        var confirmed = await accounts.ConfirmPasswordAsync(userId, password, cancellationToken);
        if (confirmed.IsFailure)
        {
            return confirmed;
        }

        await transactions.ExecuteAsync(
            async ct =>
            {
                await eraser.EraseAsync(userId, ct);
                await accounts.DeleteAccountAsync(userId, ct);
                return true;
            },
            cancellationToken);
        return Result.Success();
    }
}
