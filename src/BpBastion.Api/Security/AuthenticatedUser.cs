using System.Security.Claims;
using BpBastion.Domain.Common;

namespace BpBastion.Api.Security;

/// <summary>
/// The caller's identity, taken from the authenticated principal only — never from the request (NFR-SEC).
/// Minimal APIs resolve it through <see cref="BindAsync"/>.
/// </summary>
internal readonly record struct CurrentUser(UserId Id)
{
    public static bool TryGetUserId(ClaimsPrincipal principal, out UserId userId)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var raw = principal.FindFirstValue("sub") ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (Guid.TryParse(raw, out var guid) && guid != Guid.Empty)
        {
            userId = new UserId(guid);
            return true;
        }

        userId = default;
        return false;
    }

    // The default authorization policy already requires a valid user id, so this is a safety net.
    public static ValueTask<CurrentUser> BindAsync(HttpContext context) =>
        TryGetUserId(context.User, out var id)
            ? ValueTask.FromResult(new CurrentUser(id))
            : throw new InvalidOperationException("The authenticated principal carries no valid user id.");
}
