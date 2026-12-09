using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Vilka.Auth;
using Vilka.Errors;

namespace Vilka.Products;

public static class ProductEndpoints {
    public static IEndpointRouteBuilder MapProductEndpoints(this IEndpointRouteBuilder app) {
        var products = app.MapGroup("/api/products");

        products.MapGet("/", SearchProductsAsync);
        products.MapGet("/mine", GetMineAsync).RequireAuthorization();
        products.MapGet("/{slug}", GetBySlugAsync);

        products.MapPost("/", CreateAsync).RequireAuthorization();
        products.MapPost("/images", UploadImageAsync)
            .RequireAuthorization()
            .DisableAntiforgery(); // cookie auth is SameSite=Strict, no antiforgery token needed
        products.MapPut("/{id:int}", UpdateAsync).RequireAuthorization();
        products.MapDelete("/{id:int}", DeleteAsync).RequireAuthorization();

        return app;
    }

    private static async Task<Ok<ProductPageResponse>> SearchProductsAsync(
        ProductHandler products,
        [FromQuery] string? category,
        [FromQuery, Description("Brand slugs separated by commas")] string? brands,
        [FromQuery] int? minPrice,
        [FromQuery] int? maxPrice,
        [FromQuery] string? search,
        [FromQuery] SortOrder? sort,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 6) {

        var query = new ProductSearchQuery(category, brands, minPrice, maxPrice, search, sort, page, limit);
        var response = await products.SearchAsync(query);

        return TypedResults.Ok(response);
    }

    private static async Task<Results<Ok<ProductResponse>, NotFound>> GetBySlugAsync(
        string slug,
        ProductHandler products) {

        var product = await products.GetBySlugAsync(slug);

        return product is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(product);
    }

    private static async Task<Ok<List<ProductResponse>>> GetMineAsync(
        ClaimsPrincipal principal,
        ProductHandler products) {

        var userId = principal.GetUserId();
        var response = await products.GetMineAsync(userId);

        return TypedResults.Ok(response);
    }

    private static async Task<Results<Ok<ProductResponse>, NotFound, ValidationProblem, ProblemHttpResult>> CreateAsync(
        ProductRequest request,
        ClaimsPrincipal principal,
        ProductHandler products) {

        var userId = principal.GetUserId();
        var result = await products.CreateAsync(userId, request);

        return result.ToHttp();
    }

    private static async Task<Results<Ok<ProductResponse>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        int id,
        ProductRequest request,
        ClaimsPrincipal principal,
        ProductHandler products) {

        var userId = principal.GetUserId();
        var result = await products.UpdateAsync(userId, id, request);

        return result.ToHttp();
    }

    private static async Task<Results<NoContent, NotFound>> DeleteAsync(
        int id,
        ClaimsPrincipal principal,
        ProductHandler products) {

        var userId = principal.GetUserId();
        var deleted = await products.DeleteAsync(userId, id);

        if (deleted) {
            return TypedResults.NoContent();
        }

        return TypedResults.NotFound();
    }

    private static async Task<Results<Ok<UploadedImageResponse>, NotFound, ValidationProblem, ProblemHttpResult>> UploadImageAsync(
        IFormFile file,
        ProductHandler products) {

        await using var stream = file.OpenReadStream();
        var uploaded = new UploadedFile(file.FileName, file.Length, stream);
        var result = await products.UploadImageAsync(uploaded);

        return result.ToHttp();
    }
}

public record ProductRequest(
    [Required, StringLength(200)] string Name,
    [StringLength(4000)] string? Description,
    [Range(typeof(decimal), "0.01", "1000000000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)] decimal Price,
    [Range(typeof(decimal), "0.01", "1000000000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)] decimal? OldPrice,
    [Range(0, int.MaxValue)] int StockQuantity,
    [Range(1, int.MaxValue)] int CategoryId,
    [Range(1, int.MaxValue)] int? BrandId,
    [StringLength(100)] string? BrandName,
    [MaxLength(10)] string[]? Images,
    Dictionary<string, string>? Specs);

public record UploadedImageResponse(string Url);

public record ProductPageResponse(
    List<ProductResponse> Items,
    int Page,
    int Limit,
    int Total,
    int TotalPages);

public record ProductResponse(
    int Id,
    string Slug,
    string Name,
    string? Description,
    string Brand,
    string BrandSlug,

    decimal Price,
    decimal? OldPrice,
    int StockQuantity,
    bool InStock,
    decimal Rating,
    int ReviewCount,

    List<string> Images,
    int CategoryId,

    Dictionary<string, string> Specs);
