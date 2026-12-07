using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Vilka.Auth;
using Vilka.Data;
using Vilka.Entities;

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

    private static async Task<Results<Ok<ProductResponse>, NotFound>> GetBySlugAsync(string slug, AppDbContext db) {
        var data = await db.Products
            .AsNoTracking()
            .Where(p => p.Slug == slug)
            .Select(p => new {
                p.Id,
                p.Slug,
                p.Name,
                BrandName = p.Brand.Name,
                BrandSlug = p.Brand.Slug,
                p.Description,
                p.Price,
                p.OldPrice,
                p.StockQuantity,
                InStock = p.StockQuantity > 0,
                p.AverageRating,
                p.ReviewCount,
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
            data.BrandSlug,
            data.Price,
            data.OldPrice,
            data.StockQuantity,
            data.InStock,
            data.AverageRating,
            data.ReviewCount,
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
    private const int MaxPageLimit = 100;

    private static async Task<Ok<ProductPageResponse>> SearchProductsAsync(
            AppDbContext db,
            [FromQuery] string? category,
            [FromQuery, Description("Brand slugs separated by commas")] string? brands,
            [FromQuery] int? minPrice,
            [FromQuery] int? maxPrice,
            [FromQuery] string? search,
            [FromQuery] SortOrder? sort,
            [FromQuery] int page = 1,
            [FromQuery] int limit = 6) {

        page = Math.Max(page, 1);
        limit = Math.Clamp(limit, 1, MaxPageLimit);

        IQueryable<Product> query = db.Products.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(category)) {
            var categoryIds = await FindCategoryIdsAsync(db, category.Trim());
            if (categoryIds.Count == 0) {
                return TypedResults.Ok(new ProductPageResponse([], page, limit, 0, 0));
            }

            query = query.Where(p => categoryIds.Contains(p.CategoryId));
        }

        if (!string.IsNullOrWhiteSpace(brands)) {
            string[] brandList = brands.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (brandList.Length > 0) {
                query = query.Where(p => brandList.Contains(p.Brand.Slug));
            }
        }

        if (minPrice is not null) {
            query = query.Where(p => p.Price >= minPrice);
        }

        if (maxPrice is not null) {
            query = query.Where(p => p.Price <= maxPrice);
        }

        if (!string.IsNullOrWhiteSpace(search)) {
            var pattern = $"%{EscapeLike(search.Trim())}%";
            query = query.Where(p => EF.Functions.ILike(p.Name, pattern, "\\"));
        }

        var total = await query.CountAsync();

        query = sort switch {
            null or SortOrder.@default => query.OrderByDescending(p => p.Id), // newest first
            SortOrder.rating => query.OrderByDescending(p => p.AverageRating).ThenByDescending(p => p.Id),
            SortOrder.price_asc => query.OrderBy(p => p.Price).ThenByDescending(p => p.Id),
            SortOrder.price_desc => query.OrderByDescending(p => p.Price).ThenByDescending(p => p.Id),
            _ => throw new UnreachableException($"Out of bounds enum value: {sort}")
        };

        var skip = (int)Math.Min((long)(page - 1) * limit, int.MaxValue);

        var data = await query
            .Skip(skip)
            .Take(limit)
            .Select(p => new {
                p.Id,
                p.Slug,
                p.Name,
                BrandName = p.Brand.Name,
                BrandSlug = p.Brand.Slug,
                p.Description,
                p.Price,
                p.OldPrice,
                p.StockQuantity,
                InStock = p.StockQuantity > 0,
                p.AverageRating,
                p.ReviewCount,
                Images = p.Images.OrderBy(i => i.SortOrder).Select(i => i.Url).ToList(),
                p.CategoryId,
                Specs = p.Specs.Select(s => new { s.Key, s.Value }).ToList()
            })
            .ToListAsync();

        var items = data
            .Select(p => new ProductResponse(
                p.Id,
                p.Slug,
                p.Name,
                p.Description,
                p.BrandName,
                p.BrandSlug,
                p.Price,
                p.OldPrice,
                p.StockQuantity,
                p.InStock,
                p.AverageRating,
                p.ReviewCount,
                p.Images,
                p.CategoryId,
                p.Specs.ToDictionary(s => s.Key, s => s.Value)))
            .ToList();

        return TypedResults.Ok(new ProductPageResponse(
            items,
            page,
            limit,
            total,
            (int)Math.Ceiling(total / (double)limit)));
    }

    // Walks the category tree in memory so any depth matches
    private static async Task<List<int>> FindCategoryIdsAsync(AppDbContext db, string slug) {
        var categories = await db.Categories
            .AsNoTracking()
            .Select(c => new { c.Id, c.Slug, c.ParentCategoryId })
            .ToListAsync();

        var ids = new HashSet<int>(categories.Where(c => c.Slug == slug).Select(c => c.Id));
        var queue = new Queue<int>(ids);

        while (queue.Count > 0) {
            var parentId = queue.Dequeue();
            foreach (var child in categories.Where(c => c.ParentCategoryId == parentId)) {
                if (ids.Add(child.Id)) queue.Enqueue(child.Id);
            }
        }

        return [.. ids];
    }

    // ILIKE treats % and _ as wildcards, so user input has to be escaped
    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static async Task<Ok<List<ProductResponse>>> GetMineAsync(ClaimsPrincipal principal, AppDbContext db) {
        var sellerId = principal.GetUserId();

        var data = await db.Products
            .AsNoTracking()
            .Where(p => p.SellerId == sellerId)
            .OrderByDescending(p => p.Id)
            .Select(p => new {
                p.Id,
                p.Slug,
                p.Name,
                BrandName = p.Brand.Name,
                BrandSlug = p.Brand.Slug,
                p.Description,
                p.Price,
                p.OldPrice,
                p.StockQuantity,
                InStock = p.StockQuantity > 0,
                p.AverageRating,
                p.ReviewCount,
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
                p.BrandSlug,
                p.Price,
                p.OldPrice,
                p.StockQuantity,
                p.InStock,
                p.AverageRating,
                p.ReviewCount,
                p.Images,
                p.CategoryId,
                p.Specs.ToDictionary(s => s.Key, s => s.Value)))
            .ToList();

        return TypedResults.Ok(response);
    }

    private static async Task<Results<Ok<ProductResponse>, ValidationProblem>> CreateAsync(
        ProductRequest request,
        ClaimsPrincipal principal,
        AppDbContext db) {

        var validation = await ValidateAsync(request, db);
        if (validation is not null) return validation;

        var product = new Product {
            Slug = await UniqueSlugAsync(db, request.Name),
            Name = request.Name.Trim(),
            Description = request.Description?.Trim(),
            Price = request.Price,
            OldPrice = request.OldPrice,
            StockQuantity = request.StockQuantity,
            Brand = await ResolveBrandAsync(request, db),
            CategoryId = request.CategoryId,
            SellerId = principal.GetUserId(),
            Specs = ToSpecs(request.Specs)
        };
        AddImages(product.Images, request.Images);

        db.Products.Add(product);

        try {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) {
            // Two sellers raced to create the same slug
            return Invalid(nameof(request.Name), "A product with this name already exists, please retry.");
        }

        return TypedResults.Ok(ToResponse(product));
    }

    private static async Task<Results<Ok<ProductResponse>, NotFound, ValidationProblem>> UpdateAsync(
        int id,
        ProductRequest request,
        ClaimsPrincipal principal,
        AppDbContext db) {

        var sellerId = principal.GetUserId();

        // Someone else's product is reported as not found instead of forbidden
        var product = await db.Products
            .Include(p => p.Brand)
            .Include(p => p.Images)
            .Include(p => p.Specs)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == id && p.SellerId == sellerId);

        if (product is null) return TypedResults.NotFound();

        var validation = await ValidateAsync(request, db);
        if (validation is not null) return validation;

        product.Name = request.Name.Trim();
        product.Description = request.Description?.Trim();
        product.Price = request.Price;
        product.OldPrice = request.OldPrice;
        product.StockQuantity = request.StockQuantity;
        product.CategoryId = request.CategoryId;
        product.Brand = await ResolveBrandAsync(request, db);

        product.Images.Clear();
        AddImages(product.Images, request.Images);

        // Merge specs in place: deleting and re-inserting the same key in one
        // SaveChanges can trip the (ProductId, Key) unique index
        var specs = request.Specs?.ToDictionary(s => s.Key.Trim(), s => s.Value.Trim()) ?? [];
        foreach (var spec in product.Specs.ToList()) {
            if (specs.Remove(spec.Key, out var value)) {
                spec.Value = value;
            }
            else {
                product.Specs.Remove(spec);
            }
        }
        foreach (var (key, value) in specs) {
            product.Specs.Add(new ProductSpec { Key = key, Value = value });
        }

        await db.SaveChangesAsync();

        return TypedResults.Ok(ToResponse(product));
    }

    private static async Task<Results<NoContent, NotFound>> DeleteAsync(
        int id,
        ClaimsPrincipal principal,
        AppDbContext db) {

        var sellerId = principal.GetUserId();

        var deleted = await db.Products
            .Where(p => p.Id == id && p.SellerId == sellerId)
            .ExecuteDeleteAsync();

        return deleted == 0
            ? TypedResults.NotFound()
            : TypedResults.NoContent();
    }

    private const long MaxImageSize = 5 * 1024 * 1024;
    private static readonly string[] AllowedImageExtensions = [".jpg", ".jpeg", ".png", ".webp", ".gif"];

    private static async Task<Results<Ok<UploadedImageResponse>, ValidationProblem>> UploadImageAsync(
        IFormFile file,
        IWebHostEnvironment environment) {

        if (file.Length is 0 or > MaxImageSize) {
            return Invalid(nameof(file), "Image must be between 1 byte and 5 MB.");
        }

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedImageExtensions.Contains(extension)) {
            return Invalid(nameof(file), $"Allowed image types: {string.Join(", ", AllowedImageExtensions)}.");
        }

        var webRoot = environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot");
        var directory = Path.Combine(webRoot, "images", "products");
        Directory.CreateDirectory(directory);

        // Never reuse the client's file name
        var fileName = $"{Guid.NewGuid():N}{extension}";
        await using var stream = File.Create(Path.Combine(directory, fileName));
        await file.CopyToAsync(stream);

        return TypedResults.Ok(new UploadedImageResponse($"/images/products/{fileName}"));
    }

    private static async Task<ValidationProblem?> ValidateAsync(ProductRequest request, AppDbContext db) {
        if (!await db.Categories.AnyAsync(c => c.Id == request.CategoryId)) {
            return Invalid(nameof(request.CategoryId), "Category does not exist.");
        }

        if (request.BrandId is not null) {
            if (!await db.Brands.AnyAsync(b => b.Id == request.BrandId)) {
                return Invalid(nameof(request.BrandId), "Brand does not exist.");
            }
        }
        else if (string.IsNullOrWhiteSpace(request.BrandName)) {
            return Invalid(nameof(request.BrandName), "Provide either BrandId or BrandName.");
        }

        if (request.OldPrice is not null && request.OldPrice < request.Price) {
            return Invalid(nameof(request.OldPrice), "OldPrice must be greater than or equal to Price.");
        }

        if (request.Specs is not null) {
            var keys = request.Specs.Keys.Select(k => k.Trim()).ToList();
            if (keys.Any(string.IsNullOrEmpty)) {
                return Invalid(nameof(request.Specs), "Spec keys must not be empty.");
            }
            if (keys.Distinct().Count() != keys.Count) {
                return Invalid(nameof(request.Specs), "Spec keys must be unique.");
            }
        }

        return null;
    }

    private static async Task<Brand> ResolveBrandAsync(ProductRequest request, AppDbContext db) {
        if (request.BrandId is not null) {
            return await db.Brands.FirstAsync(b => b.Id == request.BrandId);
        }

        var name = request.BrandName!.Trim();
        var slug = Slugify(name);

        return await db.Brands.FirstOrDefaultAsync(b => b.Slug == slug)
            ?? db.Brands.Add(new Brand { Name = name, Slug = slug }).Entity;
    }

    private static async Task<string> UniqueSlugAsync(AppDbContext db, string name) {
        var baseSlug = Slugify(name);
        var slug = baseSlug;

        for (var suffix = 2; await db.Products.AnyAsync(p => p.Slug == slug); suffix++) {
            slug = $"{baseSlug}-{suffix}";
        }

        return slug;
    }

    private static string Slugify(string value) {
        var slug = new StringBuilder(value.Length);

        foreach (var c in value.Trim().ToLowerInvariant()) {
            if (char.IsLetterOrDigit(c)) {
                slug.Append(c);
            }
            else if (slug.Length > 0 && slug[^1] != '-') {
                slug.Append('-');
            }
        }

        var result = slug.ToString().Trim('-');
        return result.Length == 0 ? "product" : result;
    }

    private static void AddImages(ICollection<ProductImage> images, string[]? urls) {
        if (urls is null) return;

        var sortOrder = 0;
        foreach (var url in urls.Where(u => !string.IsNullOrWhiteSpace(u))) {
            images.Add(new ProductImage { Url = url.Trim(), SortOrder = sortOrder++ });
        }
    }

    private static List<ProductSpec> ToSpecs(Dictionary<string, string>? specs) =>
        specs?.Select(s => new ProductSpec { Key = s.Key.Trim(), Value = s.Value.Trim() }).ToList() ?? [];

    private static ProductResponse ToResponse(Product product) => new(
        product.Id,
        product.Slug,
        product.Name,
        product.Description,
        product.Brand.Name,
        product.Brand.Slug,
        product.Price,
        product.OldPrice,
        product.StockQuantity,
        product.StockQuantity > 0,
        product.AverageRating,
        product.ReviewCount,
        product.Images.OrderBy(i => i.SortOrder).Select(i => i.Url).ToList(),
        product.CategoryId,
        product.Specs.ToDictionary(s => s.Key, s => s.Value));

    private static ValidationProblem Invalid(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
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
