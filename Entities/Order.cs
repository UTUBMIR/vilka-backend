namespace Vilka.Entities;

public enum OrderStatus {
    PendingPayment,
    Paid,
    Cancelled
}

public class Order {
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;

    public OrderStatus Status { get; set; } = OrderStatus.PendingPayment;
    public decimal Total { get; set; }
    public string Currency { get; set; } = "UAH";

    public string? PaymentId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PaidAt { get; set; }

    public ICollection<OrderItem> Items { get; set; } = [];
}

public class OrderItem {
    public int Id { get; set; }

    public Guid OrderId { get; set; }
    public Order Order { get; set; } = null!;

    // Kept nullable so a product can be deleted without losing the order history
    public int? ProductId { get; set; }
    public Product? Product { get; set; }

    // Snapshot of the product at the time of the purchase
    public string ProductName { get; set; } = null!;
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
}
