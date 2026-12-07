using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Vilka.Entities;

namespace Vilka.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options) {

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<Review> Reviews => Set<Review>();


    protected override void OnModelCreating(ModelBuilder modelBuilder) {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<AppUser>(e => {
            e.Property(u => u.FullName).HasMaxLength(200);
        });

        modelBuilder.Entity<RefreshToken>(e => {
            e.Property(t => t.TokenHash).HasMaxLength(64);
            e.HasIndex(t => t.TokenHash).IsUnique();

            e.HasOne(t => t.User)
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Category>(e => {
            e.HasIndex(c => c.Slug).IsUnique();
            e.HasOne(c => c.ParentCategory).WithMany()
                .HasForeignKey(c => c.ParentCategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Product>(e => {
            e.HasIndex(p => p.Slug).IsUnique();
            e.Property(p => p.Name).HasMaxLength(200);
            e.Property(p => p.Price).HasPrecision(18, 2);
            e.Property(p => p.OldPrice).HasPrecision(18, 2);
            e.Property(p => p.AverageRating).HasPrecision(3, 2);

            e.HasOne(p => p.Brand).WithMany().HasForeignKey(p => p.BrandId);
            e.HasOne(p => p.Category).WithMany(c => c.Products)
             .HasForeignKey(p => p.CategoryId);
            e.HasOne(p => p.Seller).WithMany().HasForeignKey(p => p.SellerId)
             .OnDelete(DeleteBehavior.SetNull);

            e.HasMany(p => p.Images).WithOne().HasForeignKey(i => i.ProductId)
             .OnDelete(DeleteBehavior.Cascade);
            e.HasMany(p => p.Specs).WithOne().HasForeignKey(s => s.ProductId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProductSpec>()
         .HasIndex(s => new { s.ProductId, s.Key }).IsUnique();

        modelBuilder.Entity<CartItem>(e => {
            e.HasIndex(c => new { c.UserId, c.ProductId }).IsUnique();

            e.HasOne(c => c.User).WithMany()
             .HasForeignKey(c => c.UserId)
             .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(c => c.Product).WithMany()
             .HasForeignKey(c => c.ProductId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Order>(e => {
            e.Property(o => o.Total).HasPrecision(18, 2);
            e.Property(o => o.Currency).HasMaxLength(3);
            e.Property(o => o.PaymentId).HasMaxLength(200);
            e.Property(o => o.Status).HasConversion<string>().HasMaxLength(32);

            // Orders are financial records, they outlive the account
            e.HasOne(o => o.User).WithMany()
             .HasForeignKey(o => o.UserId)
             .OnDelete(DeleteBehavior.Restrict);

            e.HasMany(o => o.Items).WithOne(i => i.Order)
             .HasForeignKey(i => i.OrderId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrderItem>(e => {
            e.Property(i => i.UnitPrice).HasPrecision(18, 2);

            e.HasOne(i => i.Product).WithMany()
             .HasForeignKey(i => i.ProductId)
             .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Review>(e => {
            e.HasIndex(r => new { r.ProductId, r.UserId }).IsUnique();
            e.Property(r => r.Text).HasMaxLength(2000);

            e.HasOne(r => r.Product).WithMany(p => p.Reviews)
             .HasForeignKey(r => r.ProductId)
             .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(r => r.User).WithMany()
             .HasForeignKey(r => r.UserId)
             .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
