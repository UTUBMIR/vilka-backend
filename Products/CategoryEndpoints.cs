using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Vilka.Data;

namespace Vilka.Products;

public static class CategoryEndpoints {
    public static IEndpointRouteBuilder MapCategoryEndpoints(this IEndpointRouteBuilder app) {
        var categories = app.MapGroup("/api/categories");

        categories.MapGet("/", ListCategoriesAsync);

        return app;
    }

    private static async Task<Ok<List<CategoryResponse>>> ListCategoriesAsync(AppDbContext db) {
        var response = await db.Categories
            .AsNoTracking()
            .OrderBy(c => c.Id)
            .Select(c => new CategoryResponse(c.Id, c.Name, c.Slug, c.ParentCategoryId))
            .ToListAsync();

        return TypedResults.Ok(response);
    }
}

public record CategoryResponse(int Id, string Name, string Slug, int? ParentCategoryId);
