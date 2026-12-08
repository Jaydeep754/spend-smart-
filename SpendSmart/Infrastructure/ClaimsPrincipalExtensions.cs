using System.Security.Claims;

namespace SpendSmart.Infrastructure;

/// <summary>
/// The one place that reads the signed-in user's id from the auth cookie
/// (the NameIdentifier claim written by AccountController at sign-in).
/// </summary>
public static class ClaimsPrincipalExtensions
{
    /// <summary>The current user's id, or null when the claim is missing or not a number.</summary>
    public static int? GetUserId(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    /// <summary>The current user's id; throws when there is none. Use only behind [Authorize].</summary>
    public static int GetRequiredUserId(this ClaimsPrincipal user) =>
        user.GetUserId() ?? throw new InvalidOperationException("The request has no signed-in user id.");
}
