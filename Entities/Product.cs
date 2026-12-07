namespace Vilka.Entities;

public class Product {
    public int Id { get; set; }
    public string Slug { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Description { get; set; }

    public decimal Price { get; set; }
    public decimal? OldPrice { get; set; }
    public int StockQuantity { get; set; }
    public bool InStock => StockQuantity > 0;

    public decimal AverageRating { get; set; }
    public int ReviewCount { get; set; }

    public int BrandId { get; set; }
    public Brand Brand { get; set; } = null!;

    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;

    // Null for the official catalog, set when a marketplace user creates the product
    public Guid? SellerId { get; set; }
    public AppUser? Seller { get; set; }

    public ICollection<ProductImage> Images { get; set; } = [];
    public ICollection<ProductSpec> Specs { get; set; } = [];
    public ICollection<Review> Reviews { get; set; } = [];
}

public class ProductImage {
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string Url { get; set; } = null!;
    public int SortOrder { get; set; }
}

public class ProductSpec {
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string Key { get; set; } = null!;
    public string Value { get; set; } = null!;
}
