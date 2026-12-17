using System.Security.Cryptography;
using System.Text;
using EcomAPI.Api.Data;
using EcomAPI.Api.DTOs;
using EcomAPI.Api.Middleware;
using EcomAPI.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EcomAPI.Api.Services;

public class PaymentSettings
{
    public string WebhookSecret { get; set; } = "whsec_demo_ecomapi_secret_key_2026";
}

public interface IPaymentService
{
    Task<PaymentDto> CreateIntentAsync(Guid userId, bool isAdmin, CreatePaymentIntentRequest request, CancellationToken ct = default);
    Task<PaymentDto> ConfirmPaymentAsync(Guid userId, bool isAdmin, ConfirmPaymentRequest request, CancellationToken ct = default);
    Task<PaymentDto> RefundPaymentAsync(Guid paymentId, RefundPaymentRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<PaymentDto>> GetPaymentsForOrderAsync(Guid orderId, Guid userId, bool isAdmin, CancellationToken ct = default);
    Task<(bool Processed, string Message)> ProcessWebhookAsync(string rawBody, string? signatureHeader, WebhookPayloadRequest payload, CancellationToken ct = default);
    string ComputeWebhookSignature(string rawPayload);
}

public class PaymentService : IPaymentService
{
    private readonly AppDbContext _db;
    private readonly PaymentSettings _settings;

    public PaymentService(AppDbContext db, IOptions<PaymentSettings> settings)
    {
        _db = db;
        _settings = settings.Value;
    }

    public async Task<PaymentDto> CreateIntentAsync(
        Guid userId,
        bool isAdmin,
        CreatePaymentIntentRequest request,
        CancellationToken ct = default)
    {
        var order = await _db.Orders.FirstOrDefaultAsync(o => o.Id == request.OrderId, ct)
            ?? throw new NotFoundException("ORDER_NOT_FOUND", $"Order '{request.OrderId}' was not found.");

        if (!isAdmin && order.UserId != userId)
        {
            throw new ForbiddenException("FORBIDDEN", "You cannot initiate payment for another user's order.");
        }

        if (order.Status != OrderStatus.Pending)
        {
            throw new ConflictException("ORDER_NOT_PAYABLE", $"Order '{order.OrderNumber}' is '{order.Status}' and cannot be paid.");
        }

        // Return existing open intent if one already exists
        var existingIntent = await _db.Payments.FirstOrDefaultAsync(
            p => p.OrderId == order.Id && p.Status == PaymentStatus.RequiresPaymentMethod, ct);
        if (existingIntent is not null)
        {
            return MapPayment(existingIntent);
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant();
        var intentId = $"pi_{token}";
        var clientSecret = $"{intentId}_secret_{Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant()}";

        var payment = new Payment
        {
            OrderId = order.Id,
            UserId = order.UserId,
            Provider = string.IsNullOrWhiteSpace(request.Provider) ? "StripeSimulator" : request.Provider.Trim(),
            ProviderIntentId = intentId,
            ClientSecret = clientSecret,
            Amount = order.TotalAmount,
            Currency = order.Currency,
            Status = PaymentStatus.RequiresPaymentMethod
        };

        _db.Payments.Add(payment);
        await _db.SaveChangesAsync(ct);

        return MapPayment(payment);
    }

    public async Task<PaymentDto> ConfirmPaymentAsync(
        Guid userId,
        bool isAdmin,
        ConfirmPaymentRequest request,
        CancellationToken ct = default)
    {
        var payment = await _db.Payments
            .Include(p => p.Order)
            .FirstOrDefaultAsync(p => p.ProviderIntentId == request.ProviderIntentId, ct)
            ?? throw new NotFoundException("PAYMENT_NOT_FOUND", $"Payment intent '{request.ProviderIntentId}' was not found.");

        if (!isAdmin && payment.UserId != userId)
        {
            throw new ForbiddenException("FORBIDDEN", "You cannot confirm another user's payment.");
        }

        if (payment.Status == PaymentStatus.Succeeded)
        {
            return MapPayment(payment);
        }

        if (payment.Order.Status != OrderStatus.Pending)
        {
            throw new ConflictException("ORDER_NOT_PAYABLE", $"Order '{payment.Order.OrderNumber}' is already '{payment.Order.Status}'.");
        }

        payment.CardBrand = request.CardBrand;
        payment.CardLast4 = request.CardLast4.Length > 4 ? request.CardLast4[^4..] : request.CardLast4;
        payment.UpdatedAt = DateTime.UtcNow;

        if (string.Equals(request.Scenario, "fail", StringComparison.OrdinalIgnoreCase))
        {
            payment.Status = PaymentStatus.Failed;
            payment.FailureReason = "card_declined: Simulated insufficient funds";
        }
        else
        {
            payment.Status = PaymentStatus.Succeeded;
            payment.FailureReason = null;
            payment.Order.Status = OrderStatus.Paid;
            payment.Order.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync(ct);
        return MapPayment(payment);
    }

    public async Task<PaymentDto> RefundPaymentAsync(Guid paymentId, RefundPaymentRequest request, CancellationToken ct = default)
    {
        var payment = await _db.Payments
            .Include(p => p.Order)
            .FirstOrDefaultAsync(p => p.Id == paymentId, ct)
            ?? throw new NotFoundException("PAYMENT_NOT_FOUND", $"Payment '{paymentId}' was not found.");

        if (payment.Status is not (PaymentStatus.Succeeded or PaymentStatus.PartiallyRefunded))
        {
            throw new ConflictException("PAYMENT_NOT_REFUNDABLE", $"Payment in '{payment.Status}' status cannot be refunded.");
        }

        var remaining = payment.Amount - payment.RefundedAmount;
        var refundAmount = request.Amount.HasValue ? decimal.Round(request.Amount.Value, 2) : remaining;

        if (refundAmount <= 0 || refundAmount > remaining)
        {
            throw new BadRequestException("INVALID_REFUND_AMOUNT", $"Refund amount must be between 0.01 and {remaining:F2}.");
        }

        payment.RefundedAmount += refundAmount;
        payment.Status = payment.RefundedAmount >= payment.Amount
            ? PaymentStatus.Refunded
            : PaymentStatus.PartiallyRefunded;
        payment.UpdatedAt = DateTime.UtcNow;

        if (payment.Status == PaymentStatus.Refunded)
        {
            payment.Order.Status = OrderStatus.Refunded;
            payment.Order.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync(ct);
        return MapPayment(payment);
    }

    public async Task<IReadOnlyList<PaymentDto>> GetPaymentsForOrderAsync(
        Guid orderId,
        Guid userId,
        bool isAdmin,
        CancellationToken ct = default)
    {
        var order = await _db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new NotFoundException("ORDER_NOT_FOUND", $"Order '{orderId}' was not found.");

        if (!isAdmin && order.UserId != userId)
        {
            throw new ForbiddenException("FORBIDDEN", "You do not have permission to view payments for this order.");
        }

        var payments = await _db.Payments
            .AsNoTracking()
            .Where(p => p.OrderId == orderId)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(ct);

        return payments.Select(MapPayment).ToList();
    }

    public async Task<(bool Processed, string Message)> ProcessWebhookAsync(
        string rawBody,
        string? signatureHeader,
        WebhookPayloadRequest payload,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(signatureHeader))
        {
            throw new UnauthorizedException("MISSING_WEBHOOK_SIGNATURE", "Missing X-Webhook-Signature header.");
        }

        var expectedSignature = ComputeWebhookSignature(rawBody);
        var providedBytes = Encoding.UTF8.GetBytes(signatureHeader.Trim().ToLowerInvariant());
        var expectedBytes = Encoding.UTF8.GetBytes(expectedSignature.ToLowerInvariant());

        if (providedBytes.Length != expectedBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes))
        {
            throw new UnauthorizedException("INVALID_WEBHOOK_SIGNATURE", "Webhook HMAC-SHA256 signature verification failed.");
        }

        // Idempotency guard for retried webhooks
        if (await _db.WebhookEvents.AnyAsync(w => w.EventId == payload.EventId, ct))
        {
            return (false, $"Event '{payload.EventId}' already processed (idempotent skip).");
        }

        var payment = await _db.Payments
            .Include(p => p.Order)
            .FirstOrDefaultAsync(p => p.ProviderIntentId == payload.ProviderIntentId, ct)
            ?? throw new NotFoundException("PAYMENT_NOT_FOUND", $"Payment intent '{payload.ProviderIntentId}' not found.");

        switch (payload.EventType)
        {
            case "payment_intent.succeeded":
                payment.Status = PaymentStatus.Succeeded;
                payment.FailureReason = null;
                payment.Order.Status = OrderStatus.Paid;
                payment.Order.UpdatedAt = DateTime.UtcNow;
                break;

            case "payment_intent.payment_failed":
                payment.Status = PaymentStatus.Failed;
                payment.FailureReason = payload.FailureReason ?? "webhook_payment_failed";
                break;

            case "charge.refunded":
                payment.Status = PaymentStatus.Refunded;
                payment.RefundedAmount = payment.Amount;
                payment.Order.Status = OrderStatus.Refunded;
                payment.Order.UpdatedAt = DateTime.UtcNow;
                break;

            default:
                throw new BadRequestException("UNSUPPORTED_EVENT_TYPE", $"Unsupported webhook event '{payload.EventType}'.");
        }

        payment.UpdatedAt = DateTime.UtcNow;
        _db.WebhookEvents.Add(new WebhookEvent
        {
            EventId = payload.EventId,
            EventType = payload.EventType,
            PayloadJson = rawBody
        });

        await _db.SaveChangesAsync(ct);
        return (true, $"Webhook event '{payload.EventType}' processed for '{payload.ProviderIntentId}'.");
    }

    public string ComputeWebhookSignature(string rawPayload)
    {
        var keyBytes = Encoding.UTF8.GetBytes(_settings.WebhookSecret);
        var payloadBytes = Encoding.UTF8.GetBytes(rawPayload);
        using var hmac = new HMACSHA256(keyBytes);
        var hash = hmac.ComputeHash(payloadBytes);
        return $"sha256={Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    private static PaymentDto MapPayment(Payment p) =>
        new(
            p.Id,
            p.OrderId,
            p.UserId,
            p.Provider,
            p.ProviderIntentId,
            p.ClientSecret,
            p.Amount,
            p.RefundedAmount,
            p.Currency,
            p.Status.ToString(),
            p.CardBrand,
            p.CardLast4,
            p.FailureReason,
            p.CreatedAt,
            p.UpdatedAt);
}
