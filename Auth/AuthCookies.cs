namespace Vilka.Auth;

public record TokenPair(string AccessToken, string RefreshToken);

public static class AuthCookies {
    public const string Access = "access_token";
    public const string Refresh = "refresh_token";

    public static void Write(HttpContext context, TokenPair tokens, JwtOptions options) {
        var secure = context.Request.IsHttps;

        context.Response.Cookies.Append(Access, tokens.AccessToken, new CookieOptions {
            HttpOnly = true,
            Secure = secure,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            Expires = DateTimeOffset.UtcNow.AddMinutes(options.ExpiresMinutes)
        });

        context.Response.Cookies.Append(Refresh, tokens.RefreshToken, new CookieOptions {
            HttpOnly = true,
            Secure = secure,
            SameSite = SameSiteMode.Strict,
            Path = "/api/auth",
            Expires = DateTimeOffset.UtcNow.AddDays(options.RefreshExpiresDays)
        });
    }

    public static void Clear(HttpContext context) {
        context.Response.Cookies.Delete(Access, new CookieOptions { Path = "/" });
        context.Response.Cookies.Delete(Refresh, new CookieOptions { Path = "/api/auth" });
    }
}
