using System.ComponentModel.DataAnnotations;

namespace EcomAPI.Api.DTOs;

// Standard API Envelopes
public record ApiError(string Code, string Message, string? TraceId = null);

public record ApiResponse<T>(bool Success, T? Data, ApiError? Error = null);

public record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages
);

// Auth DTOs
public record RegisterRequest(
    [Required, StringLength(80, MinimumLength = 2)] string Name,
    [Required, EmailAddress] string Email,
    [Required, StringLength(100, MinimumLength = 6)] string Password
);

public record LoginRequest(
    [Required, EmailAddress] string Email,
    [Required] string Password
);

public record RefreshTokenRequest([Required] string RefreshToken);

public record UserDto(
    Guid Id,
    string Name,
    string Email,
    string Role,
    DateTime CreatedAt,
    int OrderCount = 0
);

public record TokenPairDto(
    string AccessToken,
    string RefreshToken,
    string TokenType,
    int ExpiresInSeconds,
    DateTime ExpiresAtUtc
);

public record AuthResultDto(UserDto User, TokenPairDto Tokens);

// Product DTOs
public record ProductQueryParams(
    string? Search,
    string? Category,
    decimal? MinPrice,
    decimal? MaxPrice,
    bool? InStock,
    string? SortBy = "newest",
    int Page = 1,
    int PageSize = 12,
    bool IncludeInactive = false
);

public record CreateProductRequest(
    [Required, StringLength(40, MinimumLength = 3)] string Sku,
    [Required, StringLength(160, MinimumLength = 2)] string Name,
    [Required, StringLength(1500, MinimumLength = 5)] string Description,
    [Required, StringLength(60, MinimumLength = 2)] string Category,
    [Range(0.01, 1000000)] decimal Price,
    [Range(0, 1000000)] int Stock,
    string? ImageUrl = null,
    string Currency = "USD"
);

public record UpdateProductRequest(
    [StringLength(160, MinimumLength = 2)] string? Name,
    [StringLength(1500, MinimumLength = 5)] string? Description,
    [StringLength(60, MinimumLength = 2)] string? Category,
    [Range(0.01, 1000000)] decimal? Price,
    [Range(0, 1000000)] int? Stock,
    string? ImageUrl,
    bool? IsActive
);

public record ProductDto(
    Guid Id,
    string Sku,
    string Name,
    string Slug,
    string Description,
    string Category,
    decimal Price,
    string Currency,
    int Stock,
    double Rating,
    string? ImageUrl,
    bool IsActive,
    DateTime CreatedAt,
    DateTime UpdatedAt
);

public record CategorySummaryDto(string Category, int ProductCount, decimal MinPrice, decimal MaxPrice);

// Order DTOs
public record ShippingAddressDto(
    [Required, StringLength(100)] string FullName,
    [Required, StringLength(200)] string Line1,
    [Required, StringLength(100)] string City,
    [Required, StringLength(60)] string State,
    [Required, StringLength(20)] string PostalCode,
    [Required, StringLength(2, MinimumLength = 2)] string Country
);

public record OrderItemInputDto(
    [Required] Guid ProductId,
    [Range(1, 100)] int Quantity
);

public record CreateOrderRequest(
    [Required, MinLength(1)] List<OrderItemInputDto> Items,
    [Required] ShippingAddressDto ShippingAddress,
    string? CouponCode = null
);

public record UpdateOrderStatusRequest([Required] string Status);

public record OrderItemDto(
    Guid ProductId,
    string ProductName,
    string Sku,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal
);

public record OrderDto(
    Guid Id,
    string OrderNumber,
    Guid UserId,
    string Status,
    decimal Subtotal,
    decimal TaxAmount,
    decimal ShippingAmount,
    decimal DiscountAmount,
    decimal TotalAmount,
    string Currency,
    string? CouponCode,
    ShippingAddressDto? ShippingAddress,
    string? IdempotencyKey,
    IReadOnlyList<OrderItemDto> Items,
    DateTime CreatedAt,
    DateTime UpdatedAt
);

// Payment DTOs
public record CreatePaymentIntentRequest(
    [Required] Guid OrderId,
    string Provider = "StripeSimulator"
);

public record ConfirmPaymentRequest(
    [Required] string ProviderIntentId,
    string CardBrand = "Visa",
    string CardLast4 = "4242",
    string Scenario = "succeed"
);

public record RefundPaymentRequest(
    [Range(0.01, 1000000)] decimal? Amount = null,
    string? Reason = "requested_by_customer"
);

public record WebhookPayloadRequest(
    [Required] string EventId,
    [Required] string EventType,
    [Required] string ProviderIntentId,
    string? FailureReason = null
);

public record PaymentDto(
    Guid Id,
    Guid OrderId,
    Guid UserId,
    string Provider,
    string ProviderIntentId,
    string ClientSecret,
    decimal Amount,
    decimal RefundedAmount,
    string Currency,
    string Status,
    string? CardBrand,
    string? CardLast4,
    string? FailureReason,
    DateTime CreatedAt,
    DateTime UpdatedAt
);
