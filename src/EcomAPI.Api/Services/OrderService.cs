using System.Text.Json;
using EcomAPI.Api.Data;
using EcomAPI.Api.DTOs;
using EcomAPI.Api.Middleware;
using EcomAPI.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace EcomAPI.Api.Services;

public interface IOrderService
{
    Task<(OrderDto Order, bool FromIdempotencyCache)> CreateOrderAsync(
        Guid userId,
        CreateOrderRequest request,
        string? idempotencyKey,
        CancellationToken ct = default);
    Task<PagedResult<OrderDto>> GetOrdersAsync(Guid userId, bool isAdmin, string? status, int page, int pageSize, CancellationToken ct = default);
    Task<OrderDto> GetOrderByIdAsync(Guid orderId, Guid userId, bool isAdmin, CancellationToken ct = default);
    Task<OrderDto> UpdateStatusAsync(Guid orderId, UpdateOrderStatusRequest request, CancellationToken ct = default);
    Task<OrderDto> CancelOrderAsync(Guid orderId, Guid userId, bool isAdmin, CancellationToken ct = default);
}

public class OrderService : IOrderService
{
    private readonly AppDbContext _db;

    private static readonly Dictionary<string, decimal> Coupons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SAVE10"] = 0.10m,
        ["WELCOME15"] = 0.15m
    };

    private static readonly Dictionary<OrderStatus, OrderStatus[]> AllowedTransitions = new()
    {
        [OrderStatus.Pending] = [OrderStatus.Paid, OrderStatus.Cancelled],
        [OrderStatus.Paid] = [OrderStatus.Processing, OrderStatus.Shipped, OrderStatus.Refunded],
        [OrderStatus.Processing] = [OrderStatus.Shipped, OrderStatus.Cancelled],
        [OrderStatus.Shipped] = [OrderStatus.Delivered],
        [OrderStatus.Delivered] = [OrderStatus.Refunded],
        [OrderStatus.Cancelled] = [],
        [OrderStatus.Refunded] = []
    };

    public OrderService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<(OrderDto Order, bool FromIdempotencyCache)> CreateOrderAsync(
        Guid userId,
        CreateOrderRequest request,
        string? idempotencyKey,
        CancellationToken ct = default)
    {
        var cleanKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        if (cleanKey is not null)
        {
            var existing = await _db.Orders
                .AsNoTracking()
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.UserId == userId && o.IdempotencyKey == cleanKey, ct);
            if (existing is not null)
            {
                return (MapOrder(existing), true);
            }
        }

        // Consolidate duplicate product IDs in request
        var requestedQuantities = request.Items
            .GroupBy(i => i.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        await using var transaction = await _db.Database.BeginTransactionAsync(ct);

        var productIds = requestedQuantities.Keys.ToList();
        var products = await _db.Products
            .Where(p => productIds.Contains(p.Id))
            .ToListAsync(ct);

        if (products.Count != productIds.Count)
        {
            throw new NotFoundException("PRODUCT_NOT_FOUND", "One or more products in your order do not exist.");
        }

        var orderItems = new List<OrderItem>();
        decimal subtotal = 0m;

        foreach (var product in products)
        {
            if (!product.IsActive)
            {
                throw new BadRequestException("PRODUCT_INACTIVE", $"Product '{product.Name}' is no longer available.");
            }

            var qty = requestedQuantities[product.Id];
            if (product.Stock < qty)
            {
                throw new ConflictException(
                    "INSUFFICIENT_STOCK",
                    $"Insufficient stock for '{product.Name}'. Requested {qty}, available {product.Stock}.");
            }

            product.Stock -= qty;
            product.UpdatedAt = DateTime.UtcNow;

            var lineTotal = decimal.Round(product.Price * qty, 2);
            subtotal += lineTotal;

            orderItems.Add(new OrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                Sku = product.Sku,
                UnitPrice = product.Price,
                Quantity = qty,
                LineTotal = lineTotal
            });
        }

        decimal discountAmount = 0m;
        string? appliedCoupon = null;
        if (!string.IsNullOrWhiteSpace(request.CouponCode))
        {
            var code = request.CouponCode.Trim().ToUpperInvariant();
            if (!Coupons.TryGetValue(code, out var rate))
            {
                throw new BadRequestException("INVALID_COUPON", $"Coupon code '{code}' is not valid. Try SAVE10 or WELCOME15.");
            }
            discountAmount = decimal.Round(subtotal * rate, 2);
            appliedCoupon = code;
        }

        var taxableAmount = Math.Max(0m, subtotal - discountAmount);
        var taxAmount = decimal.Round(taxableAmount * 0.08m, 2);
        var shippingAmount = taxableAmount >= 150m ? 0m : 12.99m;
        var totalAmount = decimal.Round(taxableAmount + taxAmount + shippingAmount, 2);

        var order = new Order
        {
            OrderNumber = $"ORD-{DateTime.UtcNow:yyyy}-{Random.Shared.Next(1000, 9999)}",
            UserId = userId,
            Status = OrderStatus.Pending,
            Subtotal = subtotal,
            TaxAmount = taxAmount,
            ShippingAmount = shippingAmount,
            DiscountAmount = discountAmount,
            TotalAmount = totalAmount,
            Currency = "USD",
            CouponCode = appliedCoupon,
            ShippingAddressJson = JsonSerializer.Serialize(request.ShippingAddress),
            IdempotencyKey = cleanKey,
            Items = orderItems
        };

        _db.Orders.Add(order);
        await _db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return (MapOrder(order), false);
    }

    public async Task<PagedResult<OrderDto>> GetOrdersAsync(
        Guid userId,
        bool isAdmin,
        string? status,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 50);

        var q = _db.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .AsQueryable();

        if (!isAdmin)
        {
            q = q.Where(o => o.UserId == userId);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<OrderStatus>(status.Trim(), true, out var parsedStatus))
            {
                throw new BadRequestException("INVALID_STATUS", $"Unknown order status '{status}'.");
            }
            q = q.Where(o => o.Status == parsedStatus);
        }

        q = q.OrderByDescending(o => o.CreatedAt);
        var totalCount = await q.CountAsync(ct);
        var orders = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        var items = orders.Select(MapOrder).ToList();
        var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        return new PagedResult<OrderDto>(items, page, pageSize, totalCount, totalPages);
    }

    public async Task<OrderDto> GetOrderByIdAsync(Guid orderId, Guid userId, bool isAdmin, CancellationToken ct = default)
    {
        var order = await _db.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new NotFoundException("ORDER_NOT_FOUND", $"Order '{orderId}' was not found.");

        if (!isAdmin && order.UserId != userId)
        {
            throw new ForbiddenException("FORBIDDEN", "You do not have permission to view this order.");
        }

        return MapOrder(order);
    }

    public async Task<OrderDto> UpdateStatusAsync(Guid orderId, UpdateOrderStatusRequest request, CancellationToken ct = default)
    {
        if (!Enum.TryParse<OrderStatus>(request.Status.Trim(), true, out var nextStatus))
        {
            throw new BadRequestException("INVALID_STATUS", $"Invalid order status '{request.Status}'.");
        }

        var order = await _db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new NotFoundException("ORDER_NOT_FOUND", $"Order '{orderId}' was not found.");

        if (order.Status == nextStatus)
        {
            return MapOrder(order);
        }

        if (!AllowedTransitions.TryGetValue(order.Status, out var validNext) || !validNext.Contains(nextStatus))
        {
            throw new ConflictException(
                "INVALID_STATUS_TRANSITION",
                $"Cannot transition order from '{order.Status}' to '{nextStatus}'.");
        }

        order.Status = nextStatus;
        order.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return MapOrder(order);
    }

    public async Task<OrderDto> CancelOrderAsync(Guid orderId, Guid userId, bool isAdmin, CancellationToken ct = default)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);

        var order = await _db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new NotFoundException("ORDER_NOT_FOUND", $"Order '{orderId}' was not found.");

        if (!isAdmin && order.UserId != userId)
        {
            throw new ForbiddenException("FORBIDDEN", "You do not have permission to cancel this order.");
        }

        if (order.Status is not (OrderStatus.Pending or OrderStatus.Processing))
        {
            throw new ConflictException(
                "ORDER_CANNOT_BE_CANCELLED",
                $"Orders in '{order.Status}' status cannot be cancelled directly. Issue a refund if already paid.");
        }

        // Restore product stock atomically
        var productIds = order.Items.Select(i => i.ProductId).ToList();
        var products = await _db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

        foreach (var item in order.Items)
        {
            if (products.TryGetValue(item.ProductId, out var product))
            {
                product.Stock += item.Quantity;
                product.UpdatedAt = DateTime.UtcNow;
            }
        }

        order.Status = OrderStatus.Cancelled;
        order.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return MapOrder(order);
    }

    private static OrderDto MapOrder(Order o)
    {
        ShippingAddressDto? address = null;
        try
        {
            address = JsonSerializer.Deserialize<ShippingAddressDto>(o.ShippingAddressJson);
        }
        catch
        {
            // Ignore malformed JSON in legacy rows
        }

        return new OrderDto(
            o.Id,
            o.OrderNumber,
            o.UserId,
            o.Status.ToString(),
            o.Subtotal,
            o.TaxAmount,
            o.ShippingAmount,
            o.DiscountAmount,
            o.TotalAmount,
            o.Currency,
            o.CouponCode,
            address,
            o.IdempotencyKey,
            o.Items.Select(i => new OrderItemDto(i.ProductId, i.ProductName, i.Sku, i.UnitPrice, i.Quantity, i.LineTotal)).ToList(),
            o.CreatedAt,
            o.UpdatedAt);
    }
}
