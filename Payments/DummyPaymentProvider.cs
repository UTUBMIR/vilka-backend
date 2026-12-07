namespace Vilka.Payments;

// Does not talk to any payment system: it just echoes the payment details back
// to the caller. Replace with a real provider when integrating payments.
public class DummyPaymentProvider : IPaymentProvider {
    public string Name => "dummy";

    public Task<PaymentDetails> CreatePaymentAsync(PaymentRequest request, CancellationToken cancellationToken = default) {
        var details = new PaymentDetails(
            Name,
            $"dummy_{Guid.NewGuid():N}",
            request.OrderId,
            request.Amount,
            request.Currency,
            PaymentStatus.Pending,
            DateTime.UtcNow);

        return Task.FromResult(details);
    }
}
