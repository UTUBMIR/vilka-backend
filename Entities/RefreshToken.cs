namespace Vilka.Entities;

public class RefreshToken {
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TokenHash { get; set; } = null!;
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? RevokedAt { get; set; }

    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
}
