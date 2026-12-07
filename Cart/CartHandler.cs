using Microsoft.EntityFrameworkCore;
using Npgsql;
using Vilka.Data;
using Vilka.Entities;
using Vilka.Errors;

namespace Vilka.Cart;

public class CartHandler(AppDbContext db) {
    public Task<CartResponse> GetAsync(Guid userId) => LoadAsync(userId);

    public async Task<HandlerResult<CartResponse>> AddAsync(Guid userId, AddCartItemRequest request) {
        var product = await db.Products
            .AsNoTracking()
            .Where(p => p.Id == request.ProductId)
            .Select(p => new { p.StockQuantity })
            .FirstOrDefaultAsync();

        if (product is null) return HandlerResult<CartResponse>.Missing();

        if (product.StockQuantity == 0) {
            return HandlerResult<CartResponse>.Invalid(nameof(request.ProductId), "Product is out of stock.");
        }

        var item = await db.CartItems
            .FirstOrDefaultAsync(c => c.UserId == userId && c.ProductId == request.ProductId);

        var quantity = (item?.Quantity ?? 0) + request.Quantity;
        if (quantity > product.StockQuantity) {
            return HandlerResult<CartResponse>.Invalid(nameof(request.Quantity), $"Only {product.StockQuantity} item(s) in stock.");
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
            return HandlerResult<CartResponse>.Invalid(nameof(request.ProductId), "This product is already in the cart, please retry.");
        }

        return HandlerResult<CartResponse>.Ok(await LoadAsync(userId));
    }

    public async Task<HandlerResult<CartResponse>> UpdateAsync(Guid userId, int productId, UpdateCartItemRequest request) {
        var item = await db.CartItems
            .Include(c => c.Product)
            .FirstOrDefaultAsync(c => c.UserId == userId && c.ProductId == productId);

        if (item is null) return HandlerResult<CartResponse>.Missing();

        if (request.Quantity > item.Product.StockQuantity) {
            return HandlerResult<CartResponse>.Invalid(nameof(request.Quantity), $"Only {item.Product.StockQuantity} item(s) in stock.");
        }

        item.Quantity = request.Quantity;
        await db.SaveChangesAsync();

        return HandlerResult<CartResponse>.Ok(await LoadAsync(userId));
    }

    public async Task<CartResponse?> RemoveAsync(Guid userId, int productId) {
        var removed = await db.CartItems
            .Where(c => c.UserId == userId && c.ProductId == productId)
            .ExecuteDeleteAsync();

        if (removed == 0) return null;

        return await LoadAsync(userId);
    }

    public async Task<CartResponse> ClearAsync(Guid userId) {
        await db.CartItems
            .Where(c => c.UserId == userId)
            .ExecuteDeleteAsync();

        return await LoadAsync(userId);
    }

    private async Task<CartResponse> LoadAsync(Guid userId) {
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
            items.ConvertAll(i => new CartItemResponse(
                i.ProductId,
                i.Slug,
                i.Name,
                i.ImageUrl,
                i.Price,
                i.Quantity,
                i.Price * i.Quantity,
                i.StockQuantity)),
            items.Sum(i => i.Quantity),
            items.Sum(i => i.Price * i.Quantity));
    }
}
