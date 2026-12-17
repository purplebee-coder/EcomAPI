using EcomAPI.Api.DTOs;
using EcomAPI.Api.Extensions;
using EcomAPI.Api.Models;
using EcomAPI.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EcomAPI.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/v1/orders")]
[Produces("application/json")]
public class OrdersController : ControllerBase
{
    private readonly IOrderService _orderService;

    public OrdersController(IOrderService orderService)
    {
        _orderService = orderService;
    }

    /// <summary>Create an order atomically, reserve inventory, apply coupon discounts, and honor Idempotency-Key.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<OrderDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<OrderDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateOrder(
        [FromBody] CreateOrderRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        var (order, fromCache) = await _orderService.CreateOrderAsync(User.GetUserId(), request, idempotencyKey, ct);
        if (fromCache)
        {
            Response.Headers["X-Idempotent-Replayed"] = "true";
            return Ok(new ApiResponse<OrderDto>(true, order));
        }

        return CreatedAtAction(nameof(GetOrder), new { id = order.Id }, new ApiResponse<OrderDto>(true, order));
    }

    /// <summary>List orders (customers see their own orders; admins see all orders).</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<OrderDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetOrders(
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 12,
        CancellationToken ct = default)
    {
        var result = await _orderService.GetOrdersAsync(User.GetUserId(), User.IsAdmin(), status, page, pageSize, ct);
        return Ok(new ApiResponse<PagedResult<OrderDto>>(true, result));
    }

    /// <summary>Get detailed order line items and pricing breakdown.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<OrderDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetOrder(Guid id, CancellationToken ct)
    {
        var order = await _orderService.GetOrderByIdAsync(id, User.GetUserId(), User.IsAdmin(), ct);
        return Ok(new ApiResponse<OrderDto>(true, order));
    }

    /// <summary>Transition an order status along the fulfillment lifecycle (Admin only).</summary>
    [Authorize(Roles = nameof(UserRole.Admin))]
    [HttpPatch("{id:guid}/status")]
    [ProducesResponseType(typeof(ApiResponse<OrderDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateStatus(Guid id, [FromBody] UpdateOrderStatusRequest request, CancellationToken ct)
    {
        var updated = await _orderService.UpdateStatusAsync(id, request, ct);
        return Ok(new ApiResponse<OrderDto>(true, updated));
    }

    /// <summary>Cancel an unpaid/pending order and restore reserved product inventory atomically.</summary>
    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<OrderDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CancelOrder(Guid id, CancellationToken ct)
    {
        var cancelled = await _orderService.CancelOrderAsync(id, User.GetUserId(), User.IsAdmin(), ct);
        return Ok(new ApiResponse<OrderDto>(true, cancelled));
    }
}
