using System.ComponentModel;
using System.Diagnostics;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Vilka.Data;
using Vilka.Entities;

namespace Vilka.Products;

public static class ProductEndpoints {
    public static IEndpointRouteBuilder MapProductEndpoints(this IEndpointRouteBuilder app) {
        var products = app.MapGroup("/api/products");

        products.MapGet("/", SearchProductsAsync);
        products.MapGet("/{slug}", GetBySlugAsync);

        return app;
    }

    private static async Task<Results<Ok<ProductResponse>, NotFound>> GetBySlugAsync(string slug, AppDbContext db) {
        var data = await db.Products
            .AsNoTracking()
            .Where(p => p.Slug == slug)
            .Select(p => new {
                p.Id,
                p.Slug,
                p.Name,
                BrandName = p.Brand.Name,
                p.Description,
                p.Price,
                p.OldPrice,
                InStock = p.StockQuantity > 0,
                p.AverageRating,
                Images = p.Images.OrderBy(i => i.SortOrder).Select(i => i.Url).ToList(),
                p.CategoryId,
                Specs = p.Specs.Select(s => new { s.Key, s.Value }).ToList()
            })
            .FirstOrDefaultAsync();

        if (data is null) return TypedResults.NotFound();

        var response = new ProductResponse(
            data.Id,
            data.Slug,
            data.Name,
            data.Description,
            data.BrandName,
            data.Price,
            data.OldPrice,
            data.InStock,
            data.AverageRating,
            data.Images,
            data.CategoryId,
            data.Specs.ToDictionary(s => s.Key, s => s.Value)
        );

        return TypedResults.Ok(response);
    }

    private enum SortOrder {
        @default,
        price_asc,
        price_desc,
        rating
    }
    private static async Task<Ok<List<ProductResponse>>> SearchProductsAsync(
            AppDbContext db,
            [FromQuery] string? category,
            [FromQuery, Description("Brand slugs separated by commas")] string? brands,
            [FromQuery] int? minPrice,
            [FromQuery] int? maxPrice,
            [FromQuery] string? search,
            [FromQuery] SortOrder? sort,
            [FromQuery] int page = 1,
            [FromQuery] int limit = 6) {

        IQueryable<Product> query = db.Products.AsNoTracking();
        if (category is not null) {
            query = query.Where(p => p.Category.Slug == category ||
                                     p.Category.ParentCategory!.Slug == category ||
                                     p.Category.ParentCategory!.ParentCategory!.Slug == category); // NOTE: Max search depth: 3
        }

        if (brands is not null && !string.IsNullOrWhiteSpace(brands)) {
            string[] brandList = brands.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            query = query.Where(p => brandList.Contains(p.Brand.Slug));
        }

        if (minPrice is not null) {
            query = query.Where(p => p.Price >= minPrice);
        }

        if (maxPrice is not null) {
            query = query.Where(p => p.Price <= maxPrice);
        }

        if (search is not null) {
            query = query.Where(p => p.Name.Contains(search));
        }

        query = sort switch {
            null or SortOrder.@default or SortOrder.rating => query.OrderBy(p => p.AverageRating),
            SortOrder.price_asc => query.OrderBy(p => p.Price),
            SortOrder.price_desc => query.OrderByDescending(p => p.Price),
            _ => throw new UnreachableException($"Out of bounds enum value: {sort}")
        };

        query = query
            .Skip((page - 1) * limit)
            .Take(limit);

        var data = await query
            .Select(p => new {
                p.Id,
                p.Slug,
                p.Name,
                BrandName = p.Brand.Name,
                p.Description,
                p.Price,
                p.OldPrice,
                InStock = p.StockQuantity > 0,
                p.AverageRating,
                Images = p.Images.OrderBy(i => i.SortOrder).Select(i => i.Url).ToList(),
                p.CategoryId,
                Specs = p.Specs.Select(s => new { s.Key, s.Value }).ToList()
            })
            .ToListAsync();

        var response = data
            .Select(p => new ProductResponse(
                p.Id,
                p.Slug,
                p.Name,
                p.Description,
                p.BrandName,
                p.Price,
                p.OldPrice,
                p.InStock,
                p.AverageRating,
                p.Images,
                p.CategoryId,
                p.Specs.ToDictionary(s => s.Key, s => s.Value)))
            .ToList();

        return TypedResults.Ok(response);
    }

}

public record ProductResponse(
    int Id,
    string Slug,
    string Name,
    string? Description,
    string Brand,

    decimal Price,
    decimal? OldPrice,
    bool InStock,
    decimal Rating,

    List<string> Images,
    int CategoryId,

    Dictionary<string, string> Specs);
