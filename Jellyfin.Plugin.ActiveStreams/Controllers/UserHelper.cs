using System;
using System.Linq;

namespace Jellyfin.Plugin.ActiveStreams.Controllers;

/// <summary>
/// Helper to extract current user ID from the claims principal.
/// </summary>
public static class UserHelper
{
    /// <summary>
    /// Extracts the user ID from the claims principal.
    /// </summary>
    /// <param name="user">The claims principal.</param>
    /// <returns>The user ID if found, null otherwise.</returns>
    public static Guid? GetCurrentUserId(System.Security.Claims.ClaimsPrincipal? user)
    {
        if (user == null)
        {
            return null;
        }

        // Jellyfin 12 issues the user id as the "Jellyfin-UserId" claim (Guid, "N"
        // format); 10.x used ClaimTypes.NameIdentifier. Try the 12 claim first
        // (case-insensitive, matching Jellyfin-Enhanced), then legacy fallbacks.
        // ClaimTypes.Name is deliberately absent: Jellyfin 12 issues it as
        // the username, which never parses as a user id.
        var idClaim = FindClaimValue(user, "Jellyfin-UserId")
                     ?? user.FindFirst("id")?.Value
                     ?? user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                     ?? user.FindFirst("nameidentifier")?.Value;
        if (!string.IsNullOrWhiteSpace(idClaim) && Guid.TryParse(idClaim, out var id))
        {
            return id;
        }

        return null;
    }

    private static string? FindClaimValue(System.Security.Claims.ClaimsPrincipal user, string type)
        => user.Claims.FirstOrDefault(c => c.Type.Equals(type, StringComparison.OrdinalIgnoreCase))?.Value;
}
