using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Vilka.Auth;
using Vilka.Data;
using Vilka.Email;
using Vilka.Entities;
using Vilka.Payments;

namespace Vilka.Orders;

public static class OrderEndpoints {
    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder app) {
        var orders = app.MapGroup("/api/orders").RequireAuthorization();

        orders.MapGet("/", GetMyOrdersAsync);
        orders.MapGet("/{id:guid}", GetByIdAsync);
        orders.MapPost("/checkout", CheckoutAsync);
        orders.MapPost("/{id:guid}/payment/confirm", ConfirmPaymentAsync);

        return app;
    }

    private static async Task<Ok<List<OrderResponse>>> GetMyOrdersAsync(
        ClaimsPrincipal principal,
        AppDbContext db) {

        var userId = principal.GetUserId();

        var orders = await db.Orders
            .AsNoTracking()
            .Where(o => o.UserId == userId)
            .OrderByDescending(o => o.CreatedAt)
            .SelectResponse()
            .ToListAsync();

        return TypedResults.Ok(orders);
    }

    private static async Task<Results<Ok<OrderResponse>, NotFound>> GetByIdAsync(
        Guid id,
        ClaimsPrincipal principal,
        AppDbContext db) {

        var userId = principal.GetUserId();

        var order = await db.Orders
            .AsNoTracking()
            .Where(o => o.Id == id && o.UserId == userId)
            .SelectResponse()
            .FirstOrDefaultAsync();

        return order is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(order);
    }

    private static async Task<Results<Ok<CheckoutResponse>, ValidationProblem>> CheckoutAsync(
        ClaimsPrincipal principal,
        AppDbContext db,
        IPaymentProvider payments) {

        var userId = principal.GetUserId();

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
            return Invalid("cart", "Cart is empty.");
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
                return Invalid("cart", $"Not enough stock for '{item.Name}'.");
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

        return TypedResults.Ok(new CheckoutResponse(ToResponse(order), payment));
    }

    private static async Task<Results<Ok<OrderResponse>, NotFound>> ConfirmPaymentAsync(
        Guid id,
        ClaimsPrincipal principal,
        AppDbContext db,
        IEmailService email) {

        var userId = principal.GetUserId();

        var order = await db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);

        if (order is null) return TypedResults.NotFound();

        // A real provider confirms through a webhook. The dummy provider has no
        // callback, so the client confirms explicitly until it is replaced.
        if (order.Status == OrderStatus.PendingPayment) {
            order.Status = OrderStatus.Paid;
            order.PaidAt = DateTime.UtcNow;
            await db.SaveChangesAsync();

            var userEmail = await db.Users
                .Where(u => u.Id == userId)
                .Select(u => u.Email)
                .FirstOrDefaultAsync();

            if (userEmail is not null) {
                var items = string.Concat(order.Items.Select(i =>
                    $"<li>{WebUtility.HtmlEncode(i.ProductName)} x {i.Quantity} - {i.UnitPrice * i.Quantity:0.00} {order.Currency}</li>"));

                await email.SendAsync(new EmailMessage(
                    userEmail,
                    $"Order {order.Id} paid",
                    $"<p>Your order has been paid.</p><ul>{items}</ul>" +
                    $"<p>Total: <b>{order.Total:0.00} {order.Currency}</b></p>"));
            }
        }

        return TypedResults.Ok(ToResponse(order));
    }

    private static IQueryable<OrderResponse> SelectResponse(this IQueryable<Order> orders) =>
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

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}

public record OrderItemResponse(
    int? ProductId,
    string ProductName,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal);

public record OrderResponse(
    Guid Id,
    OrderStatus Status,
    decimal Total,
    string Currency,
    DateTime CreatedAt,
    DateTime? PaidAt,
    List<OrderItemResponse> Items);

public record CheckoutResponse(
    OrderResponse Order,
    PaymentDetails Payment);
