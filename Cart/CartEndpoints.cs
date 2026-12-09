using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Vilka.Auth;
using Vilka.Errors;

namespace Vilka.Cart;

public static class CartEndpoints {
    public static IEndpointRouteBuilder MapCartEndpoints(this IEndpointRouteBuilder app) {
        var cart = app.MapGroup("/api/cart").RequireAuthorization();

        cart.MapGet("/", GetCartAsync);
        cart.MapPost("/items", AddItemAsync);
        cart.MapPut("/items/{productId:int}", UpdateItemAsync);
        cart.MapDelete("/items/{productId:int}", RemoveItemAsync);
        cart.MapDelete("/", ClearAsync);

        return app;
    }

    private static async Task<Ok<CartResponse>> GetCartAsync(
        ClaimsPrincipal principal,
        CartHandler cart) {

        var userId = principal.GetUserId();
        var response = await cart.GetAsync(userId);

        return TypedResults.Ok(response);
    }

    private static async Task<Results<Ok<CartResponse>, NotFound, ValidationProblem, ProblemHttpResult>> AddItemAsync(
        AddCartItemRequest request,
        ClaimsPrincipal principal,
        CartHandler cart) {

        var userId = principal.GetUserId();
        var result = await cart.AddAsync(userId, request);

        return result.ToHttp();
    }

    private static async Task<Results<Ok<CartResponse>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateItemAsync(
        int productId,
        UpdateCartItemRequest request,
        ClaimsPrincipal principal,
        CartHandler cart) {

        var userId = principal.GetUserId();
        var result = await cart.UpdateAsync(userId, productId, request);

        return result.ToHttp();
    }

    private static async Task<Results<Ok<CartResponse>, NotFound>> RemoveItemAsync(
        int productId,
        ClaimsPrincipal principal,
        CartHandler cart) {

        var userId = principal.GetUserId();
        var response = await cart.RemoveAsync(userId, productId);

        return response is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(response);
    }

    private static async Task<Ok<CartResponse>> ClearAsync(
        ClaimsPrincipal principal,
        CartHandler cart) {

        var userId = principal.GetUserId();
        var response = await cart.ClearAsync(userId);

        return TypedResults.Ok(response);
    }
}

public record AddCartItemRequest(
    [Range(1, int.MaxValue)] int ProductId,
    [Range(1, 999)] int Quantity = 1);

public record UpdateCartItemRequest(
    [Range(1, 999)] int Quantity);

public record CartItemResponse(
    int ProductId,
    string Slug,
    string Name,
    string? ImageUrl,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal,
    int AvailableStock);

public record CartResponse(
    List<CartItemResponse> Items,
    int TotalItems,
    decimal Total);
