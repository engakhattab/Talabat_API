using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Talabat.Domain.Aggregates.Catalog;

namespace Talabat.Infrastructure.Persistence.Configurations;

internal static class CatalogSeedData
{
    private static readonly DateTime SeedCreatedAt =
        new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static void SeedRestaurants(EntityTypeBuilder<Restaurant> builder)
    {
        builder.HasData(
            new
            {
                Id = 1,
                Name = "Cairo Grill",
                Description = "Charcoal grilled meals and sides.",
                ImageUrl = CatalogImages.CairoGrill,
                IsActive = true,
                IsPaused = false,
                CreatedAt = SeedCreatedAt,
                IsDeleted = false
            },
            new
            {
                Id = 2,
                Name = "Nile Pizza",
                Description = "Fresh pizza and baked pasta.",
                ImageUrl = CatalogImages.NilePizza,
                IsActive = true,
                IsPaused = false,
                CreatedAt = SeedCreatedAt,
                IsDeleted = false
            });

        builder.OwnsOne(restaurant => restaurant.OpeningHours)
            .HasData(
                new
                {
                    RestaurantId = 1,
                    Start = new TimeOnly(10, 0),
                    End = new TimeOnly(23, 0)
                },
                new
                {
                    RestaurantId = 2,
                    Start = new TimeOnly(11, 0),
                    End = new TimeOnly(1, 0)
                });

        builder.OwnsOne(restaurant => restaurant.PickupAddress)
            .HasData(
                new
                {
                    RestaurantId = 1,
                    Street = "1 Demo Grill Street",
                    City = "Cairo",
                    BuildingNumber = "1",
                    Floor = "Ground Floor"
                },
                new
                {
                    RestaurantId = 2,
                    Street = "2 Demo Pizza Street",
                    City = "Cairo",
                    BuildingNumber = "2",
                    Floor = (string?)null
                });
    }

    public static void SeedProducts(EntityTypeBuilder<Product> builder)
    {
        builder.HasData(
            new
            {
                Id = 101,
                RestaurantId = 1,
                Name = "Mixed Grill Plate",
                Description = "Chicken, kofta, rice, and salad.",
                ImageUrl = CatalogImages.MixedGrillPlate,
                IsAvailable = true,
                CreatedAt = SeedCreatedAt,
                IsDeleted = false
            },
            new
            {
                Id = 102,
                RestaurantId = 1,
                Name = "Chicken Shawarma",
                Description = "Grilled chicken wrap with garlic sauce.",
                ImageUrl = CatalogImages.ChickenShawarma,
                IsAvailable = true,
                CreatedAt = SeedCreatedAt,
                IsDeleted = false
            },
            new
            {
                Id = 201,
                RestaurantId = 2,
                Name = "Margherita Pizza",
                Description = "Tomato, mozzarella, and basil.",
                ImageUrl = CatalogImages.MargheritaPizza,
                IsAvailable = true,
                CreatedAt = SeedCreatedAt,
                IsDeleted = false
            },
            new
            {
                Id = 202,
                RestaurantId = 2,
                Name = "Baked Penne",
                Description = "Penne pasta with tomato sauce and cheese.",
                ImageUrl = CatalogImages.BakedPenne,
                IsAvailable = true,
                CreatedAt = SeedCreatedAt,
                IsDeleted = false
            });

        builder.OwnsOne(product => product.CurrentPrice)
            .HasData(
                new { ProductId = 101, Amount = 185m },
                new { ProductId = 102, Amount = 95m },
                new { ProductId = 201, Amount = 140m },
                new { ProductId = 202, Amount = 125m });
    }
}
