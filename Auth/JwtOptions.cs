using System.ComponentModel.DataAnnotations;

namespace Vilka.Auth;

public class JwtOptions {
    public const string SectionName = "Jwt";

    [Required, MinLength(32)]
    public string Key { get; set; } = string.Empty;

    [Required]
    public string Issuer { get; set; } = string.Empty;

    [Required]
    public string Audience { get; set; } = string.Empty;

    [Range(1, 1440)] // 24h
    public int ExpiresMinutes { get; set; } = 15;

    public int ExpiresInSeconds => ExpiresMinutes * 60;

    [Range(1, 365)]
    public int RefreshExpiresDays { get; set; } = 7;
}
