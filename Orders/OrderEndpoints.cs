using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Vilka.Auth;
using Vilka.Entities;
using Vilka.Errors;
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
        OrderHandler orders) {

        var userId = principal.GetUserId();
        var response = await orders.GetMineAsync(userId);

        return TypedResults.Ok(response);
    }

    private static async Task<Results<Ok<OrderResponse>, NotFound>> GetByIdAsync(
        Guid id,
        ClaimsPrincipal principal,
        OrderHandler orders) {

        var userId = principal.GetUserId();
        var order = await orders.GetByIdAsync(userId, id);

        return order is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(order);
    }

    private static async Task<Results<Ok<CheckoutResponse>, NotFound, ValidationProblem, ProblemHttpResult>> CheckoutAsync(
        ClaimsPrincipal principal,
        OrderHandler orders) {

        var userId = principal.GetUserId();
        var result = await orders.CheckoutAsync(userId);

        return result.ToHttp();
    }

    private static async Task<Results<Ok<OrderResponse>, NotFound, ValidationProblem, ProblemHttpResult>> ConfirmPaymentAsync(
        Guid id,
        ClaimsPrincipal principal,
        OrderHandler orders) {

        var userId = principal.GetUserId();
        var result = await orders.ConfirmPaymentAsync(userId, id);

        return result.ToHttp();
    }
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
