using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Vilka.Auth;
using Vilka.Errors;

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
        ReviewHandler reviews) {

        var response = await reviews.GetForProductAsync(slug);

        return response is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(response);
    }

    private static async Task<Results<Ok<ReviewResponse>, NotFound, ValidationProblem, ProblemHttpResult>> CreateReviewAsync(
        int productId,
        CreateReviewRequest request,
        ClaimsPrincipal principal,
        ReviewHandler reviews) {

        var userId = principal.GetUserId();
        var result = await reviews.CreateAsync(userId, productId, request);

        return result.ToHttp();
    }

    private static async Task<Results<NoContent, NotFound>> DeleteReviewAsync(
        int productId,
        ClaimsPrincipal principal,
        ReviewHandler reviews) {

        var userId = principal.GetUserId();
        var deleted = await reviews.DeleteAsync(userId, productId);

        if (deleted) {
            return TypedResults.NoContent();
        }

        return TypedResults.NotFound();
    }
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
