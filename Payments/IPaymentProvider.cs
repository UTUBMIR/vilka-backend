namespace Vilka.Payments;

// Boundary between the marketplace and a payment system. The order flow only
// depends on this interface, so the dummy provider can be replaced with a real
// one (Stripe, YooKassa, ...) by changing the registration in Program.cs.
public interface IPaymentProvider {
    string Name { get; }

    Task<PaymentDetails> CreatePaymentAsync(PaymentRequest request, CancellationToken cancellationToken = default);
}

public record PaymentRequest(
    Guid OrderId,
    decimal Amount,
    string Currency,
    string? Description = null);

public record PaymentDetails(
    string Provider,
    string PaymentId,
    Guid OrderId,
    decimal Amount,
    string Currency,
    PaymentStatus Status,
    DateTime CreatedAt);

public enum PaymentStatus {
    Pending,
    Succeeded,
    Failed,
    Cancelled
}
