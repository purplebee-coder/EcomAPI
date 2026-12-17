using System.Security.Claims;
using EcomAPI.Api.Middleware;
using EcomAPI.Api.Models;

namespace EcomAPI.Api.Extensions;

public static class ClaimsPrincipalExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal user)
    {
        var rawId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        if (!Guid.TryParse(rawId, out var userId))
        {
            throw new UnauthorizedException("INVALID_CLAIMS", "Authenticated user ID claim is missing or invalid.");
        }
        return userId;
    }

    public static bool IsAdmin(this ClaimsPrincipal user) =>
        user.IsInRole(nameof(UserRole.Admin));
}
