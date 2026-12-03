using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Vilka.Data;
using Vilka.Entities;

namespace Vilka.Auth;

public class TokenService(AppDbContext db, JwtOptions options) {
    private readonly JwtOptions _options = options;

    public string CreateAccessToken(AppUser user, IEnumerable<string> roles) {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Key));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim> {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));

        var descriptor = new SecurityTokenDescriptor {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddMinutes(_options.ExpiresMinutes),
            SigningCredentials = credentials
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    public async Task<(string Raw, RefreshToken Entity)> IssueRefreshTokenAsync(AppUser user, CancellationToken cancellationToken = default) {
        var raw = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

        var entity = new RefreshToken {
            TokenHash = Hash(raw),
            UserId = user.Id,
            ExpiresAt = DateTime.UtcNow.AddDays(_options.RefreshExpiresDays)
        };

        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync(cancellationToken);

        return (raw, entity);
    }

    public Task<RefreshToken?> FindRefreshTokenAsync(string raw, CancellationToken cancellationToken = default) {
        var hash = Hash(raw);

        return db.RefreshTokens
            .AsNoTracking()
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
    }

    public async Task<(string Raw, RefreshToken Entity)?> RotateAsync(RefreshToken current, CancellationToken cancellationToken = default) {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var revoked = await db.RefreshTokens
            .Where(t => t.Id == current.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAt, DateTime.UtcNow), cancellationToken);

        if (revoked == 0) {
            await transaction.RollbackAsync(cancellationToken);
            return null;
        }

        var issued = await IssueRefreshTokenAsync(current.User, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return issued;
    }

    public Task RevokeAsync(RefreshToken token, CancellationToken cancellationToken = default) {
        if (token.RevokedAt is not null) {
            return Task.CompletedTask;
        }

        return db.RefreshTokens
            .Where(t => t.Id == token.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAt, DateTime.UtcNow), cancellationToken);
    }

    public Task<int> RevokeAllForUserAsync(Guid userId, CancellationToken cancellationToken = default) {
        return db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAt, DateTime.UtcNow), cancellationToken);
    }

    private static string Hash(string raw)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
}
