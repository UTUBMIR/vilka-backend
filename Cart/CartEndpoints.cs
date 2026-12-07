using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Vilka.Auth;
using Vilka.Data;
using Vilka.Entities;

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
        AppDbContext db) {

        return TypedResults.Ok(await LoadCartAsync(db, principal.GetUserId()));
    }

    private static async Task<Results<Ok<CartResponse>, NotFound, ValidationProblem>> AddItemAsync(
        AddCartItemRequest request,
        ClaimsPrincipal principal,
        AppDbContext db) {

        var userId = principal.GetUserId();

        var product = await db.Products
            .AsNoTracking()
            .Where(p => p.Id == request.ProductId)
            .Select(p => new { p.StockQuantity })
            .FirstOrDefaultAsync();

        if (product is null) return TypedResults.NotFound();

        if (product.StockQuantity == 0) {
            return Invalid(nameof(request.ProductId), "Product is out of stock.");
        }

        var item = await db.CartItems
            .FirstOrDefaultAsync(c => c.UserId == userId && c.ProductId == request.ProductId);

        var quantity = (item?.Quantity ?? 0) + request.Quantity;
        if (quantity > product.StockQuantity) {
            return Invalid(nameof(request.Quantity), $"Only {product.StockQuantity} item(s) in stock.");
        }

        if (item is null) {
            db.CartItems.Add(new CartItem { UserId = userId, ProductId = request.ProductId, Quantity = quantity });
        }
        else {
            item.Quantity = quantity;
        }

        try {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) {
            // Two adds for the same product raced each other
            return Invalid(nameof(request.ProductId), "This product is already in the cart, please retry.");
        }

        return TypedResults.Ok(await LoadCartAsync(db, userId));
    }

    private static async Task<Results<Ok<CartResponse>, NotFound, ValidationProblem>> UpdateItemAsync(
        int productId,
        UpdateCartItemRequest request,
        ClaimsPrincipal principal,
        AppDbContext db) {

        var userId = principal.GetUserId();

        var item = await db.CartItems
            .Include(c => c.Product)
            .FirstOrDefaultAsync(c => c.UserId == userId && c.ProductId == productId);

        if (item is null) return TypedResults.NotFound();

        if (request.Quantity > item.Product.StockQuantity) {
            return Invalid(nameof(request.Quantity), $"Only {item.Product.StockQuantity} item(s) in stock.");
        }

        item.Quantity = request.Quantity;
        await db.SaveChangesAsync();

        return TypedResults.Ok(await LoadCartAsync(db, userId));
    }

    private static async Task<Results<Ok<CartResponse>, NotFound>> RemoveItemAsync(
        int productId,
        ClaimsPrincipal principal,
        AppDbContext db) {

        var userId = principal.GetUserId();

        var removed = await db.CartItems
            .Where(c => c.UserId == userId && c.ProductId == productId)
            .ExecuteDeleteAsync();

        return removed == 0
            ? TypedResults.NotFound()
            : TypedResults.Ok(await LoadCartAsync(db, userId));
    }

    private static async Task<Ok<CartResponse>> ClearAsync(
        ClaimsPrincipal principal,
        AppDbContext db) {

        var userId = principal.GetUserId();

        await db.CartItems
            .Where(c => c.UserId == userId)
            .ExecuteDeleteAsync();

        return TypedResults.Ok(await LoadCartAsync(db, userId));
    }

    private static async Task<CartResponse> LoadCartAsync(AppDbContext db, Guid userId) {
        var items = await db.CartItems
            .AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderBy(c => c.CreatedAt)
            .Select(c => new {
                c.ProductId,
                c.Product.Slug,
                c.Product.Name,
                ImageUrl = c.Product.Images.OrderBy(i => i.SortOrder).Select(i => i.Url).FirstOrDefault(),
                c.Product.Price,
                c.Product.StockQuantity,
                c.Quantity
            })
            .ToListAsync();

        return new CartResponse(
            items.Select(i => new CartItemResponse(
                i.ProductId,
                i.Slug,
                i.Name,
                i.ImageUrl,
                i.Price,
                i.Quantity,
                i.Price * i.Quantity,
                i.StockQuantity)).ToList(),
            items.Sum(i => i.Quantity),
            items.Sum(i => i.Price * i.Quantity));
    }

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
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
