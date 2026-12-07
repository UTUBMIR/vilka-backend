using System.Net;
using Microsoft.EntityFrameworkCore;
using Vilka.Data;
using Vilka.Email;
using Vilka.Entities;
using Vilka.Errors;
using Vilka.Payments;

namespace Vilka.Orders;

public class OrderHandler(AppDbContext db, IPaymentProvider payments, IEmailService email) {
    public async Task<List<OrderResponse>> GetMineAsync(Guid userId) {
        return await SelectResponse(db.Orders
            .AsNoTracking()
            .Where(o => o.UserId == userId)
            .OrderByDescending(o => o.CreatedAt))
            .ToListAsync();
    }

    public async Task<OrderResponse?> GetByIdAsync(Guid userId, Guid id) {
        return await SelectResponse(db.Orders
            .AsNoTracking()
            .Where(o => o.Id == id && o.UserId == userId))
            .FirstOrDefaultAsync();
    }

    public async Task<HandlerResult<CheckoutResponse>> CheckoutAsync(Guid userId) {
        await using var transaction = await db.Database.BeginTransactionAsync();

        var cartItems = await db.CartItems
            .Where(c => c.UserId == userId)
            .OrderBy(c => c.CreatedAt)
            .Select(c => new {
                c.ProductId,
                c.Quantity,
                c.Product.Name,
                c.Product.Price
            })
            .ToListAsync();

        if (cartItems.Count == 0) {
            return HandlerResult<CheckoutResponse>.Invalid("cart", "Cart is empty.");
        }

        var order = new Order { UserId = userId };

        foreach (var item in cartItems) {
            // Guarded decrement: the stock check and the update happen in one
            // statement, so two checkouts cannot oversell the same product
            var reserved = await db.Products
                .Where(p => p.Id == item.ProductId && p.StockQuantity >= item.Quantity)
                .ExecuteUpdateAsync(setters => setters.SetProperty(
                    p => p.StockQuantity, p => p.StockQuantity - item.Quantity));

            if (reserved == 0) {
                return HandlerResult<CheckoutResponse>.Invalid("cart", $"Not enough stock for '{item.Name}'.");
            }

            order.Items.Add(new OrderItem {
                ProductId = item.ProductId,
                ProductName = item.Name,
                UnitPrice = item.Price,
                Quantity = item.Quantity
            });
        }

        order.Total = order.Items.Sum(i => i.UnitPrice * i.Quantity);
        db.Orders.Add(order);

        await db.CartItems
            .Where(c => c.UserId == userId)
            .ExecuteDeleteAsync();

        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        var payment = await payments.CreatePaymentAsync(
            new PaymentRequest(order.Id, order.Total, order.Currency, $"Order {order.Id}"));

        order.PaymentId = payment.PaymentId;
        await db.SaveChangesAsync();

        return HandlerResult<CheckoutResponse>.Ok(new CheckoutResponse(ToResponse(order), payment));
    }

    public async Task<HandlerResult<OrderResponse>> ConfirmPaymentAsync(Guid userId, Guid id) {
        var order = await db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);

        if (order is null) return HandlerResult<OrderResponse>.Missing();

        // A real provider confirms through a webhook. The dummy provider has no
        // callback, so the client confirms explicitly until it is replaced.
        if (order.Status == OrderStatus.PendingPayment) {
            order.Status = OrderStatus.Paid;
            order.PaidAt = DateTime.UtcNow;
            await db.SaveChangesAsync();

            await SendReceiptAsync(order, userId);
        }

        return HandlerResult<OrderResponse>.Ok(ToResponse(order));
    }

    private async Task SendReceiptAsync(Order order, Guid userId) {
        var userEmail = await db.Users
            .Where(u => u.Id == userId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync();

        if (userEmail is null) return;

        var items = string.Concat(order.Items.Select(i =>
            $"<li>{WebUtility.HtmlEncode(i.ProductName)} x {i.Quantity} - {i.UnitPrice * i.Quantity:0.00} {order.Currency}</li>"));

        await email.SendAsync(new EmailMessage(
            userEmail,
            $"Order {order.Id} paid",
            $"<p>Your order has been paid.</p><ul>{items}</ul>" +
            $"<p>Total: <b>{order.Total:0.00} {order.Currency}</b></p>"));
    }

    private static IQueryable<OrderResponse> SelectResponse(IQueryable<Order> orders) =>
        orders.Select(o => new OrderResponse(
            o.Id,
            o.Status,
            o.Total,
            o.Currency,
            o.CreatedAt,
            o.PaidAt,
            o.Items.Select(i => new OrderItemResponse(
                i.ProductId,
                i.ProductName,
                i.UnitPrice,
                i.Quantity,
                i.UnitPrice * i.Quantity)).ToList()));

    private static OrderResponse ToResponse(Order order) => new(
        order.Id,
        order.Status,
        order.Total,
        order.Currency,
        order.CreatedAt,
        order.PaidAt,
        order.Items.Select(i => new OrderItemResponse(
            i.ProductId,
            i.ProductName,
            i.UnitPrice,
            i.Quantity,
            i.UnitPrice * i.Quantity)).ToList());
}
