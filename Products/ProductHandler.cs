using System.Diagnostics;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Vilka.Data;
using Vilka.Entities;
using Vilka.Errors;
using Vilka.Storage;

namespace Vilka.Products;

public class ProductHandler(AppDbContext db, IFileStorage storage) {
    public const long MaxImageSize = 5 * 1024 * 1024;
    public static readonly string[] AllowedImageExtensions = [".jpg", ".jpeg", ".png", ".webp", ".gif"];

    private const int MaxPageLimit = 100;

    public async Task<ProductPageResponse> SearchAsync(ProductSearchQuery request) {
        var page = Math.Max(request.Page, 1);
        var limit = Math.Clamp(request.Limit, 1, MaxPageLimit);

        IQueryable<Product> query = db.Products.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(request.Category)) {
            var categoryIds = await FindCategoryIdsAsync(request.Category.Trim());
            if (categoryIds.Count == 0) {
                return new ProductPageResponse([], page, limit, 0, 0);
            }

            query = query.Where(p => categoryIds.Contains(p.CategoryId));
        }

        if (!string.IsNullOrWhiteSpace(request.Brands)) {
            string[] brandList = request.Brands.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (brandList.Length > 0) {
                query = query.Where(p => brandList.Contains(p.Brand.Slug));
            }
        }

        if (request.MinPrice is not null) {
            query = query.Where(p => p.Price >= request.MinPrice);
        }

        if (request.MaxPrice is not null) {
            query = query.Where(p => p.Price <= request.MaxPrice);
        }

        if (!string.IsNullOrWhiteSpace(request.Search)) {
            var pattern = $"%{EscapeLike(request.Search.Trim())}%";
            query = query.Where(p => EF.Functions.ILike(p.Name, pattern, "\\"));
        }

        var total = await query.CountAsync();

        query = request.Sort switch {
            null or SortOrder.@default => query.OrderByDescending(p => p.Id), // newest first
            SortOrder.rating => query.OrderByDescending(p => p.AverageRating).ThenByDescending(p => p.Id),
            SortOrder.price_asc => query.OrderBy(p => p.Price).ThenByDescending(p => p.Id),
            SortOrder.price_desc => query.OrderByDescending(p => p.Price).ThenByDescending(p => p.Id),
            _ => throw new UnreachableException($"Out of bounds enum value: {request.Sort}")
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

        return new ProductPageResponse(
            items,
            page,
            limit,
            total,
            (int)Math.Ceiling(total / (double)limit));
    }

    public async Task<ProductResponse?> GetBySlugAsync(string slug) {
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

        if (data is null) return null;

        return new ProductResponse(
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
            data.Specs.ToDictionary(s => s.Key, s => s.Value));
    }

    public async Task<List<ProductResponse>> GetMineAsync(Guid sellerId) {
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

        return data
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
    }

    public async Task<HandlerResult<ProductResponse>> CreateAsync(Guid sellerId, ProductRequest request) {
        var validation = await ValidateAsync(request);
        if (validation is not null) return HandlerResult<ProductResponse>.Invalid(validation);

        var product = new Product {
            Slug = await UniqueSlugAsync(request.Name),
            Name = request.Name.Trim(),
            Description = request.Description?.Trim(),
            Price = request.Price,
            OldPrice = request.OldPrice,
            StockQuantity = request.StockQuantity,
            Brand = await ResolveBrandAsync(request),
            CategoryId = request.CategoryId,
            SellerId = sellerId,
            Specs = ToSpecs(request.Specs)
        };
        AddImages(product.Images, request.Images);

        db.Products.Add(product);

        try {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) {
            // Two sellers raced to create the same slug
            return HandlerResult<ProductResponse>.Invalid(nameof(request.Name), "A product with this name already exists, please retry.");
        }

        return HandlerResult<ProductResponse>.Ok(ToResponse(product));
    }

    public async Task<HandlerResult<ProductResponse>> UpdateAsync(Guid sellerId, int id, ProductRequest request) {
        // Someone else's product is reported as not found instead of forbidden
        var product = await db.Products
            .Include(p => p.Brand)
            .Include(p => p.Images)
            .Include(p => p.Specs)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == id && p.SellerId == sellerId);

        if (product is null) return HandlerResult<ProductResponse>.Missing();

        var validation = await ValidateAsync(request);
        if (validation is not null) return HandlerResult<ProductResponse>.Invalid(validation);

        product.Name = request.Name.Trim();
        product.Description = request.Description?.Trim();
        product.Price = request.Price;
        product.OldPrice = request.OldPrice;
        product.StockQuantity = request.StockQuantity;
        product.CategoryId = request.CategoryId;
        product.Brand = await ResolveBrandAsync(request);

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

        return HandlerResult<ProductResponse>.Ok(ToResponse(product));
    }

    public async Task<bool> DeleteAsync(Guid sellerId, int id) {
        var deleted = await db.Products
            .Where(p => p.Id == id && p.SellerId == sellerId)
            .ExecuteDeleteAsync();

        return deleted > 0;
    }

    public async Task<HandlerResult<UploadedImageResponse>> UploadImageAsync(UploadedFile file, CancellationToken cancellationToken = default) {
        if (file.Length is 0 or > MaxImageSize) {
            return HandlerResult<UploadedImageResponse>.Invalid("file", "Image must be between 1 byte and 5 MB.");
        }

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedImageExtensions.Contains(extension)) {
            return HandlerResult<UploadedImageResponse>.Invalid("file", $"Allowed image types: {string.Join(", ", AllowedImageExtensions)}.");
        }

        var url = await storage.SaveAsync(file.Content, file.FileName, cancellationToken);

        return HandlerResult<UploadedImageResponse>.Ok(new UploadedImageResponse(url));
    }

    // Walks the category tree in memory so any depth matches
    private async Task<List<int>> FindCategoryIdsAsync(string slug) {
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

    private async Task<Dictionary<string, string[]>?> ValidateAsync(ProductRequest request) {
        if (!await db.Categories.AnyAsync(c => c.Id == request.CategoryId)) {
            return Errors(nameof(request.CategoryId), "Category does not exist.");
        }

        if (request.BrandId is not null) {
            if (!await db.Brands.AnyAsync(b => b.Id == request.BrandId)) {
                return Errors(nameof(request.BrandId), "Brand does not exist.");
            }
        }
        else if (string.IsNullOrWhiteSpace(request.BrandName)) {
            return Errors(nameof(request.BrandName), "Provide either BrandId or BrandName.");
        }

        if (request.OldPrice is not null && request.OldPrice < request.Price) {
            return Errors(nameof(request.OldPrice), "OldPrice must be greater than or equal to Price.");
        }

        if (request.Specs is not null) {
            var keys = request.Specs.Keys.Select(k => k.Trim()).ToList();
            if (keys.Any(string.IsNullOrEmpty)) {
                return Errors(nameof(request.Specs), "Spec keys must not be empty.");
            }
            if (keys.Distinct().Count() != keys.Count) {
                return Errors(nameof(request.Specs), "Spec keys must be unique.");
            }
        }

        return null;
    }

    private static Dictionary<string, string[]> Errors(string field, string message) =>
        new() { [field] = [message] };

    private async Task<Brand> ResolveBrandAsync(ProductRequest request) {
        if (request.BrandId is not null) {
            return await db.Brands.FirstAsync(b => b.Id == request.BrandId);
        }

        var name = request.BrandName!.Trim();
        var slug = Slugify(name);

        return await db.Brands.FirstOrDefaultAsync(b => b.Slug == slug)
            ?? db.Brands.Add(new Brand { Name = name, Slug = slug }).Entity;
    }

    private async Task<string> UniqueSlugAsync(string name) {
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
}

public enum SortOrder {
    @default,
    price_asc,
    price_desc,
    rating
}

public record ProductSearchQuery(
    string? Category,
    string? Brands,
    int? MinPrice,
    int? MaxPrice,
    string? Search,
    SortOrder? Sort,
    int Page = 1,
    int Limit = 6);

public record UploadedFile(string FileName, long Length, Stream Content);
