using System.Text;
using System.Text.Json;
using EcomAPI.Api.DTOs;
using EcomAPI.Api.Extensions;
using EcomAPI.Api.Middleware;
using EcomAPI.Api.Models;
using EcomAPI.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EcomAPI.Api.Controllers;

[ApiController]
[Route("api/v1/payments")]
[Produces("application/json")]
public class PaymentsController : ControllerBase
{
    private readonly IPaymentService _paymentService;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public PaymentsController(IPaymentService paymentService)
    {
        _paymentService = paymentService;
    }

    /// <summary>Create a payment intent for a pending order.</summary>
    [Authorize]
    [HttpPost("intent")]
    [ProducesResponseType(typeof(ApiResponse<PaymentDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateIntent([FromBody] CreatePaymentIntentRequest request, CancellationToken ct)
    {
        var payment = await _paymentService.CreateIntentAsync(User.GetUserId(), User.IsAdmin(), request, ct);
        return StatusCode(StatusCodes.Status201Created, new ApiResponse<PaymentDto>(true, payment));
    }

    /// <summary>Confirm a payment intent with simulated card outcome ('succeed' or 'fail').</summary>
    [Authorize]
    [HttpPost("confirm")]
    [ProducesResponseType(typeof(ApiResponse<PaymentDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmPayment([FromBody] ConfirmPaymentRequest request, CancellationToken ct)
    {
        var payment = await _paymentService.ConfirmPaymentAsync(User.GetUserId(), User.IsAdmin(), request, ct);
        return Ok(new ApiResponse<PaymentDto>(true, payment));
    }

    /// <summary>Receive and verify HMAC-SHA256 signed payment gateway webhooks idempotently.</summary>
    [AllowAnonymous]
    [HttpPost("webhook")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> HandleWebhook(
        [FromHeader(Name = "X-Webhook-Signature")] string? signature,
        CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var rawBody = await reader.ReadToEndAsync(ct);

        WebhookPayloadRequest? payload;
        try
        {
            payload = JsonSerializer.Deserialize<WebhookPayloadRequest>(rawBody, JsonOptions);
        }
        catch (JsonException)
        {
            throw new BadRequestException("INVALID_WEBHOOK_JSON", "Webhook body is not valid JSON.");
        }

        if (payload is null ||
            string.IsNullOrWhiteSpace(payload.EventId) ||
            string.IsNullOrWhiteSpace(payload.EventType) ||
            string.IsNullOrWhiteSpace(payload.ProviderIntentId))
        {
            throw new BadRequestException("INVALID_WEBHOOK_PAYLOAD", "Webhook requires eventId, eventType, and providerIntentId.");
        }

        var (processed, message) = await _paymentService.ProcessWebhookAsync(rawBody, signature, payload, ct);
        return Ok(new ApiResponse<object>(true, new { processed, message, eventId = payload.EventId }));
    }

    /// <summary>Generate a valid HMAC-SHA256 X-Webhook-Signature for testing webhook deliveries in the demo sandbox.</summary>
    [Authorize]
    [HttpPost("webhook/sign-demo")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SignDemoWebhook(CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var rawBody = await reader.ReadToEndAsync(ct);
        var signature = _paymentService.ComputeWebhookSignature(rawBody);
        return Ok(new ApiResponse<object>(true, new { signature, rawPayload = rawBody }));
    }

    /// <summary>Issue a full or partial refund for a succeeded payment (Admin only).</summary>
    [Authorize(Roles = nameof(UserRole.Admin))]
    [HttpPost("{paymentId:guid}/refund")]
    [ProducesResponseType(typeof(ApiResponse<PaymentDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RefundPayment(Guid paymentId, [FromBody] RefundPaymentRequest request, CancellationToken ct)
    {
        var payment = await _paymentService.RefundPaymentAsync(paymentId, request, ct);
        return Ok(new ApiResponse<PaymentDto>(true, payment));
    }

    /// <summary>List payment transactions and receipts for a specific order.</summary>
    [Authorize]
    [HttpGet("order/{orderId:guid}")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PaymentDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPaymentsForOrder(Guid orderId, CancellationToken ct)
    {
        var payments = await _paymentService.GetPaymentsForOrderAsync(orderId, User.GetUserId(), User.IsAdmin(), ct);
        return Ok(new ApiResponse<IReadOnlyList<PaymentDto>>(true, payments));
    }
}
