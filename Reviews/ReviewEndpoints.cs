using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Vilka.Auth;
using Vilka.Data;
using Vilka.Entities;

namespace Vilka.Reviews;

public static class ReviewEndpoints {
    public static IEndpointRouteBuilder MapReviewEndpoints(this IEndpointRouteBuilder app) {
        var products = app.MapGroup("/api/products");

        products.MapGet("/{slug}/reviews", ListReviewsAsync);
        products.MapPost("/{productId:int}/reviews", CreateReviewAsync).RequireAuthorization();
        products.MapDelete("/{productId:int}/reviews", DeleteReviewAsync).RequireAuthorization();

        return app;
    }

    private static async Task<Results<Ok<List<ReviewResponse>>, NotFound>> ListReviewsAsync(
        string slug,
        AppDbContext db) {

        var productId = await db.Products
            .Where(p => p.Slug == slug)
            .Select(p => (int?)p.Id)
            .FirstOrDefaultAsync();

        if (productId is null) return TypedResults.NotFound();

        // Rating-only reviews still count toward the product rating, they are
        // just not shown to the frontend
        var reviews = await db.Reviews
            .AsNoTracking()
            .Where(r => r.ProductId == productId && r.Text != null)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new ReviewResponse(r.Id, r.User.FullName, r.Rating, r.Text, r.CreatedAt))
            .ToListAsync();

        return TypedResults.Ok(reviews);
    }

    private static async Task<Results<Ok<ReviewResponse>, NotFound, ValidationProblem>> CreateReviewAsync(
        int productId,
        CreateReviewRequest request,
        ClaimsPrincipal principal,
        AppDbContext db) {

        var userId = principal.GetUserId();

        if (!await db.Products.AnyAsync(p => p.Id == productId)) {
            return TypedResults.NotFound();
        }

        if (await db.Reviews.AnyAsync(r => r.ProductId == productId && r.UserId == userId)) {
            return Invalid("You have already reviewed this product.");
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
            return Invalid("You have already reviewed this product.");
        }

        await RecalculateRatingAsync(db, productId);

        var userName = await db.Users
            .Where(u => u.Id == userId)
            .Select(u => u.FullName)
            .FirstAsync();

        return TypedResults.Ok(new ReviewResponse(review.Id, userName, review.Rating, review.Text, review.CreatedAt));
    }

    private static async Task<Results<NoContent, NotFound>> DeleteReviewAsync(
        int productId,
        ClaimsPrincipal principal,
        AppDbContext db) {

        var userId = principal.GetUserId();

        var deleted = await db.Reviews
            .Where(r => r.ProductId == productId && r.UserId == userId)
            .ExecuteDeleteAsync();

        if (deleted == 0) return TypedResults.NotFound();

        await RecalculateRatingAsync(db, productId);

        return TypedResults.NoContent();
    }

    private static async Task RecalculateRatingAsync(AppDbContext db, int productId) {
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

    private static ValidationProblem Invalid(string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["review"] = [message] });
}

public record CreateReviewRequest(
    [Range(1, 5)] int Rating,
    [StringLength(2000)] string? Text);

public record ReviewResponse(
    int Id,
    string UserName,
    int Rating,
    string? Text,
    DateTime CreatedAt);
