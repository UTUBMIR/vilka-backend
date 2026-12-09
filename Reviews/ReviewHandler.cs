using Microsoft.EntityFrameworkCore;
using Npgsql;
using Vilka.Data;
using Vilka.Entities;
using Vilka.Errors;

namespace Vilka.Reviews;

public class ReviewHandler(AppDbContext db) {
    public async Task<List<ReviewResponse>?> GetForProductAsync(string slug) {
        var productId = await db.Products
            .Where(p => p.Slug == slug)
            .Select(p => (int?)p.Id)
            .FirstOrDefaultAsync();

        if (productId is null) return null;

        // Rating-only reviews still count toward the product rating, they are
        // just not shown to the frontend
        return await db.Reviews
            .AsNoTracking()
            .Where(r => r.ProductId == productId && r.Text != null)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new ReviewResponse(r.Id, r.User.FullName, r.Rating, r.Text, r.CreatedAt))
            .ToListAsync();
    }

    public async Task<HandlerResult<ReviewResponse>> CreateAsync(Guid userId, int productId, CreateReviewRequest request) {
        if (!await db.Products.AnyAsync(p => p.Id == productId)) {
            return HandlerResult<ReviewResponse>.Missing();
        }

        // Only buyers can review: the product must appear in one of the user's paid orders
        var purchased = await db.OrderItems.AnyAsync(i =>
            i.ProductId == productId &&
            i.Order.UserId == userId &&
            i.Order.Status == OrderStatus.Paid);

        if (!purchased) {
            return HandlerResult<ReviewResponse>.Denied("You can only review products you have purchased.");
        }

        if (await db.Reviews.AnyAsync(r => r.ProductId == productId && r.UserId == userId)) {
            return HandlerResult<ReviewResponse>.Invalid("review", "You have already reviewed this product.");
        }

        var review = new Review {
            ProductId = productId,
            UserId = userId,
            Rating = request.Rating,
            Text = string.IsNullOrWhiteSpace(request.Text) ? null : request.Text.Trim()
        };

        db.Reviews.Add(review);

        try {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) {
            // Two reviews for the same product raced each other
            return HandlerResult<ReviewResponse>.Invalid("review", "You have already reviewed this product.");
        }

        await RecalculateRatingAsync(productId);

        var userName = await db.Users
            .Where(u => u.Id == userId)
            .Select(u => u.FullName)
            .FirstAsync();

        return HandlerResult<ReviewResponse>.Ok(
            new ReviewResponse(review.Id, userName, review.Rating, review.Text, review.CreatedAt));
    }

    public async Task<bool> DeleteAsync(Guid userId, int productId) {
        var deleted = await db.Reviews
            .Where(r => r.ProductId == productId && r.UserId == userId)
            .ExecuteDeleteAsync();

        if (deleted == 0) return false;

        await RecalculateRatingAsync(productId);

        return true;
    }

    private async Task RecalculateRatingAsync(int productId) {
        var ratings = await db.Reviews
            .Where(r => r.ProductId == productId)
            .Select(r => r.Rating)
            .ToListAsync();

        var average = ratings.Count == 0 ? 0m : Math.Round((decimal)ratings.Average(), 2);
        var count = ratings.Count;

        await db.Products
            .Where(p => p.Id == productId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(p => p.AverageRating, average)
                .SetProperty(p => p.ReviewCount, count));
    }
}
