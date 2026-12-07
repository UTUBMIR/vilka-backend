using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Vilka.Data;

namespace Vilka.Products;

public static class BrandEndpoints {
    public static IEndpointRouteBuilder MapBrandEndpoints(this IEndpointRouteBuilder app) {
        var brands = app.MapGroup("/api/brands");

        brands.MapGet("/", ListBrandsAsync);

        return app;
    }

    private static async Task<Ok<List<BrandResponse>>> ListBrandsAsync(AppDbContext db) {
        var response = await db.Brands
            .AsNoTracking()
            .OrderBy(b => b.Name)
            .Select(b => new BrandResponse(b.Id, b.Name, b.Slug))
            .ToListAsync();

        return TypedResults.Ok(response);
    }
}

public record BrandResponse(int Id, string Name, string Slug);
