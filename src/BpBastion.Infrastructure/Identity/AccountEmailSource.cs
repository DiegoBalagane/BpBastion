using BpBastion.Application.Identity;
using BpBastion.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Identity;

/// <summary>
/// Worker side of an account e-mail: generates the token of a pending request and stores its hash. A redelivery
/// replaces the hash, so only the link of the last e-mail works.
/// </summary>
internal sealed class AccountEmailSource(BpDbContext db, TimeProvider clock) : IAccountEmailSource
{
    public async Task<AccountEmailDraft?> PrepareAsync(Guid requestId, Guid userId, CancellationToken cancellationToken)
    {
        var request = await db.AccountTokens
            .FirstOrDefaultAsync(t => t.Id == requestId && t.UserId == userId, cancellationToken);
        if (request is null || request.UsedAtUtc is not null || request.ExpiresAtUtc <= clock.GetUtcNow())
        {
            return null;
        }

        AccountEmailKind? kind = request.Purpose switch
        {
            AccountTokenPurpose.EmailConfirmation => AccountEmailKind.EmailConfirmation,
            AccountTokenPurpose.PasswordReset => AccountEmailKind.PasswordReset,
            AccountTokenPurpose.EmailChange => AccountEmailKind.EmailChange,
            _ => null,
        };
        var address = request.NewEmail
            ?? await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(cancellationToken);
        if (kind is not { } value || address is null)
        {
            return null;
        }

        var token = SecretCodes.NewToken();
        request.TokenHash = SecretCodes.Hash(token);
        await db.SaveChangesAsync(cancellationToken);
        return new AccountEmailDraft(value, address, token);
    }
}
