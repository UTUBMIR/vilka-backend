using Microsoft.AspNetCore.Identity;

namespace Vilka.Entities;

public class AppUser : IdentityUser<Guid> {
    public string FullName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
