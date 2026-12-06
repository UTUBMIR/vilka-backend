using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Vilka.Entities;

namespace Vilka.Auth;

public static class AuthEndpoints {
    public const string RateLimitPolicy = "auth";

    // A refresh token revoked this recently is treated as a parallel refresh
    // (two requests racing), not as a stolen token being replayed
    private static readonly TimeSpan RefreshReuseGrace = TimeSpan.FromSeconds(30);

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app, JwtOptions options) {
        var auth = app.MapGroup("/api/auth");

        auth.MapPost("/register", RegisterAsync).RequireRateLimiting(RateLimitPolicy);
        auth.MapPost("/login", LoginAsync)
            .RequireRateLimiting(RateLimitPolicy)
            .Produces(StatusCodes.Status401Unauthorized);

        auth.MapPost("/refresh", RefreshAsync)
            .Produces(StatusCodes.Status401Unauthorized);

        auth.MapPost("/logout", LogoutAsync);
        auth.MapGet("/me", MeAsync)
            .RequireAuthorization()
            .Produces(StatusCodes.Status401Unauthorized);

        return app;
    }

    private static async Task<Results<Ok<RegisterResponse>, ValidationProblem>> RegisterAsync(
        RegisterRequest request,
        UserManager<AppUser> users) {

        var user = new AppUser {
            UserName = request.Email,
            Email = request.Email,
            FullName = request.FullName ?? string.Empty
        };

        try {
            var result = await users.CreateAsync(user, request.Password);
            if (!result.Succeeded) {
                return TypedResults.ValidationProblem(
                    result.Errors
                        .GroupBy(e => e.Code)
                        .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()));
            }
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) {
            // Two registrations with the same email raced past the Identity check
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> {
                ["Email"] = ["Email is already registered."]
            });
        }

        return TypedResults.Ok(new RegisterResponse(user.Id, user.Email));
    }

    private static async Task<Results<Ok<SessionResponse>, UnauthorizedHttpResult>> LoginAsync(
        LoginRequest request,
        HttpContext context,
        UserManager<AppUser> users,
        TokenService tokens,
        JwtOptions options) {

        var user = await users.FindByEmailAsync(request.Email);
        if (user is null) {
            return TypedResults.Unauthorized();
        }

        // Same 401 for locked-out and wrong-password so the response doesn't leak
        // whether the account exists
        if (await users.IsLockedOutAsync(user)) {
            return TypedResults.Unauthorized();
        }

        if (!await users.CheckPasswordAsync(user, request.Password)) {
            await users.AccessFailedAsync(user);
            return TypedResults.Unauthorized();
        }

        await users.ResetAccessFailedCountAsync(user);

        var (rawRefresh, _) = await tokens.IssueRefreshTokenAsync(user, context.RequestAborted);
        return await WriteSessionAsync(context, user, rawRefresh, users, tokens, options);
    }

    private static async Task<Results<Ok<SessionResponse>, UnauthorizedHttpResult>> RefreshAsync(
        HttpContext context,
        UserManager<AppUser> users,
        TokenService tokens,
        JwtOptions options) {

        if (!context.Request.Cookies.TryGetValue(AuthCookies.Refresh, out var raw) || string.IsNullOrEmpty(raw)) {
            return TypedResults.Unauthorized();
        }

        var token = await tokens.FindRefreshTokenAsync(raw, context.RequestAborted);
        if (token is null) {
            AuthCookies.Clear(context);
            return TypedResults.Unauthorized();
        }

        // A revoked token coming back means it was rotated already. Right after a
        // rotation this is just a parallel refresh from the same client, so leave
        // the cookies alone, later replays are treated as a stolen token
        if (token.RevokedAt is not null) {
            if (DateTime.UtcNow - token.RevokedAt.Value <= RefreshReuseGrace) {
                return TypedResults.Unauthorized();
            }

            await tokens.RevokeAllForUserAsync(token.UserId, context.RequestAborted);
            AuthCookies.Clear(context);
            return TypedResults.Unauthorized();
        }

        if (token.ExpiresAt <= DateTime.UtcNow) {
            AuthCookies.Clear(context);
            return TypedResults.Unauthorized();
        }

        var rotated = await tokens.RotateAsync(token, context.RequestAborted);
        if (rotated is null) {
            // Lost the race to another request that rotated this token first
            return TypedResults.Unauthorized();
        }

        return await WriteSessionAsync(context, token.User, rotated.Value.Raw, users, tokens, options);
    }

    private static async Task<NoContent> LogoutAsync(HttpContext context, TokenService tokens) {
        if (context.Request.Cookies.TryGetValue(AuthCookies.Refresh, out var raw) && !string.IsNullOrEmpty(raw)) {
            var token = await tokens.FindRefreshTokenAsync(raw, context.RequestAborted);
            if (token is not null) {
                await tokens.RevokeAsync(token, context.RequestAborted);
            }
        }

        AuthCookies.Clear(context);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<UserResponse>, UnauthorizedHttpResult>> MeAsync(ClaimsPrincipal principal, UserManager<AppUser> users) {
        var user = await users.GetUserAsync(principal);
        return user is null
            ? TypedResults.Unauthorized()
            : TypedResults.Ok(new UserResponse(user.Id, user.Email, user.FullName));
    }

    private static async Task<Ok<SessionResponse>> WriteSessionAsync(
        HttpContext context,
        AppUser user,
        string rawRefresh,
        UserManager<AppUser> users,
        TokenService tokens,
        JwtOptions options) {

        var roles = await users.GetRolesAsync(user);
        var accessToken = tokens.CreateAccessToken(user, roles);

        AuthCookies.Write(context, new TokenPair(accessToken, rawRefresh), options);

        return TypedResults.Ok(new SessionResponse(user.Id, user.Email, options.ExpiresInSeconds));
    }
}

public record RegisterRequest(
    [Required, EmailAddress, StringLength(256)] string Email,
    [Required, StringLength(128, MinimumLength = 8)] string Password,
    [StringLength(200)] string? FullName);

public record LoginRequest(
    [Required, EmailAddress, StringLength(256)] string Email,
    [Required, StringLength(128)] string Password);

public record RegisterResponse(Guid Id, string? Email);

public record SessionResponse(Guid Id, string? Email, int ExpiresIn);

public record UserResponse(Guid Id, string? Email, string FullName);
