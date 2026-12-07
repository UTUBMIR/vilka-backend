namespace Vilka.Entities;

public class Review {
    public int Id { get; set; }

    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;

    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;

    public int Rating { get; set; }

    // Null when the user only rated the product - it still counts toward the
    // product rating, it just has nothing to show in a review list
    public string? Text { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
