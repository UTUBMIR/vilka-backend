using System.Security.Claims;

namespace Vilka.Auth;

public static class ClaimsPrincipalExtensions {
    public static Guid GetUserId(this ClaimsPrincipal principal) {
        var value = principal.FindFirstValue(ClaimTypes.NameIdentifier);

        return Guid.TryParse(value, out var userId)
            ? userId
            : throw new InvalidOperationException("The authenticated user is missing a valid subject claim.");
    }
}
