using System.Text.Json;
using EcomAPI.Api.Models;
using EcomAPI.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace EcomAPI.Api.Data;

public static class DbSeeder
{
    public static async Task SeedAsync(AppDbContext db, IPasswordHasher passwordHasher)
    {
        if (await db.Users.AnyAsync())
        {
            return;
        }

        var admin = new User
        {
            Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Name = "Store Admin",
            Email = "admin@ecomapi.dev",
            PasswordHash = passwordHasher.Hash("Admin@123"),
            Role = UserRole.Admin
        };

        var customer = new User
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            Name = "Alex Mercer",
            Email = "alex@ecomapi.dev",
            PasswordHash = passwordHasher.Hash("Customer@123"),
            Role = UserRole.Customer
        };

        db.Users.AddRange(admin, customer);

        var products = new List<Product>
        {
            new()
            {
                Id = Guid.Parse("aaaa0001-0000-0000-0000-000000000001"),
                Sku = "AUD-ANC-001",
                Name = "Studio Pro Wireless ANC Headphones",
                Slug = "studio-pro-wireless-anc-headphones",
                Description = "Flagship hybrid active noise-canceling over-ear headphones with 45h battery life and spatial audio.",
                Category = "Audio",
                Price = 249.99m,
                Stock = 38,
                Rating = 4.9,
                ImageUrl = "https://images.unsplash.com/photo-1505740420928-5e560c06d30e?auto=format&fit=crop&w=600&q=80"
            },
            new()
            {
                Id = Guid.Parse("aaaa0002-0000-0000-0000-000000000002"),
                Sku = "KEY-MEC-002",
                Name = "Keychron Q1 Mechanical Keyboard",
                Slug = "keychron-q1-mechanical-keyboard",
                Description = "CNC machined aluminum 75% mechanical keyboard with hot-swappable tactile switches and RGB backlight.",
                Category = "Peripherals",
                Price = 179.00m,
                Stock = 24,
                Rating = 4.8,
                ImageUrl = "https://images.unsplash.com/photo-1587829741301-dc798b83add3?auto=format&fit=crop&w=600&q=80"
            },
            new()
            {
                Id = Guid.Parse("aaaa0003-0000-0000-0000-000000000003"),
                Sku = "WTC-SMT-003",
                Name = "Apex Titanium Smartwatch Series 5",
                Slug = "apex-titanium-smartwatch-series-5",
                Description = "Sapphire crystal AMOLED fitness & biometric watch with dual-band GPS and 7-day battery endurance.",
                Category = "Wearables",
                Price = 329.50m,
                Stock = 19,
                Rating = 4.7,
                ImageUrl = "https://images.unsplash.com/photo-1523275335684-37898b6baf30?auto=format&fit=crop&w=600&q=80"
            },
            new()
            {
                Id = Guid.Parse("aaaa0004-0000-0000-0000-000000000004"),
                Sku = "HUB-USB-004",
                Name = "Thunderbolt 4 Pro 12-in-1 Dock",
                Slug = "thunderbolt-4-pro-12-in-1-dock",
                Description = "Dual 4K 60Hz display dock with 96W host charging, 2.5Gb Ethernet, and UHS-II SD card reader.",
                Category = "Accessories",
                Price = 149.00m,
                Stock = 52,
                Rating = 4.6,
                ImageUrl = "https://images.unsplash.com/photo-1625842268584-8f3296236761?auto=format&fit=crop&w=600&q=80"
            },
            new()
            {
                Id = Guid.Parse("aaaa0005-0000-0000-0000-000000000005"),
                Sku = "MON-4K-005",
                Name = "UltraSharp 27\" 4K USB-C Creator Monitor",
                Slug = "ultrasharp-27-4k-usbc-creator-monitor",
                Description = "Factory-calibrated IPS Black 4K display covering 98% DCI-P3 with single-cable 90W power delivery.",
                Category = "Displays",
                Price = 549.00m,
                Stock = 12,
                Rating = 4.9,
                ImageUrl = "https://images.unsplash.com/photo-1527443224154-c4a3942d3acf?auto=format&fit=crop&w=600&q=80"
            },
            new()
            {
                Id = Guid.Parse("aaaa0006-0000-0000-0000-000000000006"),
                Sku = "CAM-WEB-006",
                Name = "Lumina 4K HDR Streaming Webcam",
                Slug = "lumina-4k-hdr-streaming-webcam",
                Description = "Sony STARVIS sensor webcam with AI auto-framing, dual beamforming mics, and privacy shutter.",
                Category = "Peripherals",
                Price = 129.99m,
                Stock = 41,
                Rating = 4.5,
                ImageUrl = "https://images.unsplash.com/photo-1587826080692-f439cd0b70da?auto=format&fit=crop&w=600&q=80"
            },
            new()
            {
                Id = Guid.Parse("aaaa0007-0000-0000-0000-000000000007"),
                Sku = "SPK-POR-007",
                Name = "Acoustic Pulse Portable Bluetooth Speaker",
                Slug = "acoustic-pulse-portable-speaker",
                Description = "IP67 waterproof 360-degree portable speaker with deep passive bass radiators and USB-C fast charge.",
                Category = "Audio",
                Price = 89.50m,
                Stock = 65,
                Rating = 4.6,
                ImageUrl = "https://images.unsplash.com/photo-1608043152269-423dbba4e7e1?auto=format&fit=crop&w=600&q=80"
            },
            new()
            {
                Id = Guid.Parse("aaaa0008-0000-0000-0000-000000000008"),
                Sku = "STD-ERG-008",
                Name = "Arc Aluminum Ergonomic Laptop Stand",
                Slug = "arc-aluminum-ergonomic-laptop-stand",
                Description = "Precision anodized aluminum riser with cable pass-through and ventilated thermal cooling geometry.",
                Category = "Accessories",
                Price = 59.00m,
                Stock = 80,
                Rating = 4.8,
                ImageUrl = "https://images.unsplash.com/photo-1527864550417-7fd91fc51a46?auto=format&fit=crop&w=600&q=80"
            }
        };

        db.Products.AddRange(products);

        // Seed one completed sample order + payment for immediate demonstration
        var sampleOrder = new Order
        {
            Id = Guid.Parse("bbbb0001-0000-0000-0000-000000000001"),
            OrderNumber = "ORD-2026-1001",
            UserId = customer.Id,
            Status = OrderStatus.Paid,
            Subtotal = 428.99m,
            TaxAmount = 34.32m,
            ShippingAmount = 0.00m,
            DiscountAmount = 0.00m,
            TotalAmount = 463.31m,
            Currency = "USD",
            ShippingAddressJson = JsonSerializer.Serialize(new
            {
                FullName = "Alex Mercer",
                Line1 = "742 Evergreen Terrace",
                City = "Austin",
                State = "TX",
                PostalCode = "78701",
                Country = "US"
            }),
            IdempotencyKey = "seed-order-1001",
            Items = new List<OrderItem>
            {
                new()
                {
                    ProductId = products[0].Id,
                    ProductName = products[0].Name,
                    Sku = products[0].Sku,
                    UnitPrice = products[0].Price,
                    Quantity = 1,
                    LineTotal = products[0].Price
                },
                new()
                {
                    ProductId = products[1].Id,
                    ProductName = products[1].Name,
                    Sku = products[1].Sku,
                    UnitPrice = products[1].Price,
                    Quantity = 1,
                    LineTotal = products[1].Price
                }
            }
        };

        var samplePayment = new Payment
        {
            Id = Guid.Parse("cccc0001-0000-0000-0000-000000000001"),
            OrderId = sampleOrder.Id,
            UserId = customer.Id,
            Provider = "StripeSimulator",
            ProviderIntentId = "pi_seed_3Qx9DemoIntent1001",
            ClientSecret = "pi_seed_3Qx9DemoIntent1001_secret_demo",
            Amount = sampleOrder.TotalAmount,
            Currency = "USD",
            Status = PaymentStatus.Succeeded,
            CardBrand = "Visa",
            CardLast4 = "4242"
        };

        db.Orders.Add(sampleOrder);
        db.Payments.Add(samplePayment);

        await db.SaveChangesAsync();
    }
}
