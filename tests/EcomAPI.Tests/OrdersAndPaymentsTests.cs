using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EcomAPI.Api.DTOs;
using EcomAPI.Tests.Infrastructure;

namespace EcomAPI.Tests;

public class OrdersAndPaymentsTests : IClassFixture<EcomApiFactory>
{
    private readonly EcomApiFactory _factory;

    private static readonly ShippingAddressDto DefaultAddress = new(
        "Alex Mercer", "742 Evergreen Terrace", "Austin", "TX", "78701", "US");

    public OrdersAndPaymentsTests(EcomApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task CreateOrder_Computes_Coupon_Tax_Shipping_And_Honors_Idempotency()
    {
        using var adminClient = _factory.CreateClient();
        await _factory.LoginAsAdminAsync(adminClient);

        // Create dedicated products so stock assertions are isolated
        var p1 = (await EcomApiFactory.ReadEnvelopeAsync<ProductDto>(await adminClient.PostAsJsonAsync(
            "/api/v1/products",
            new CreateProductRequest($"ORD-A-{Guid.NewGuid():N}"[..16], "Order Item A", "Test product A", "Audio", 100.00m, 10))))!.Data!;
        var p2 = (await EcomApiFactory.ReadEnvelopeAsync<ProductDto>(await adminClient.PostAsJsonAsync(
            "/api/v1/products",
            new CreateProductRequest($"ORD-B-{Guid.NewGuid():N}"[..16], "Order Item B", "Test product B", "Audio", 50.00m, 5))))!.Data!;

        using var custClient = _factory.CreateClient();
        await _factory.LoginAsCustomerAsync(custClient);

        var idemKey = $"idem-{Guid.NewGuid():N}";
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders");
        req.Headers.Add("Idempotency-Key", idemKey);
        req.Content = JsonContent.Create(new CreateOrderRequest(
            [new OrderItemInputDto(p1.Id, 1), new OrderItemInputDto(p2.Id, 1)],
            DefaultAddress,
            "SAVE10"));

        var createResp = await custClient.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var order = (await EcomApiFactory.ReadEnvelopeAsync<OrderDto>(createResp))!.Data!;

        // Subtotal = 150, SAVE10 = 15 -> taxable = 135 (< 150 so shipping = 12.99), tax = 10.80, total = 158.79
        Assert.Equal(150.00m, order.Subtotal);
        Assert.Equal(15.00m, order.DiscountAmount);
        Assert.Equal(10.80m, order.TaxAmount);
        Assert.Equal(12.99m, order.ShippingAmount);
        Assert.Equal(158.79m, order.TotalAmount);

        // Replay with same Idempotency-Key -> 200 OK with X-Idempotent-Replayed: true and no second stock deduction
        var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders");
        replayReq.Headers.Add("Idempotency-Key", idemKey);
        replayReq.Content = JsonContent.Create(new CreateOrderRequest(
            [new OrderItemInputDto(p1.Id, 1), new OrderItemInputDto(p2.Id, 1)],
            DefaultAddress,
            "SAVE10"));

        var replayResp = await custClient.SendAsync(replayReq);
        Assert.Equal(HttpStatusCode.OK, replayResp.StatusCode);
        Assert.True(replayResp.Headers.TryGetValues("X-Idempotent-Replayed", out var vals) && vals.Contains("true"));
        var replayedOrder = (await EcomApiFactory.ReadEnvelopeAsync<OrderDto>(replayResp))!.Data!;
        Assert.Equal(order.Id, replayedOrder.Id);

        // Verify stock was deducted only once
        var p1After = (await EcomApiFactory.ReadEnvelopeAsync<ProductDto>(await custClient.GetAsync($"/api/v1/products/{p1.Id}")))!.Data!;
        var p2After = (await EcomApiFactory.ReadEnvelopeAsync<ProductDto>(await custClient.GetAsync($"/api/v1/products/{p2.Id}")))!.Data!;
        Assert.Equal(9, p1After.Stock);
        Assert.Equal(4, p2After.Stock);
    }

    [Fact]
    public async Task CreateOrder_Rolls_Back_Atomically_On_Insufficient_Stock_And_Cancel_Restores_Stock()
    {
        using var adminClient = _factory.CreateClient();
        await _factory.LoginAsAdminAsync(adminClient);

        var pOk = (await EcomApiFactory.ReadEnvelopeAsync<ProductDto>(await adminClient.PostAsJsonAsync(
            "/api/v1/products",
            new CreateProductRequest($"ATM-A-{Guid.NewGuid():N}"[..16], "Atomic Item A", "Available item", "Peripherals", 200.00m, 8))))!.Data!;
        var pLow = (await EcomApiFactory.ReadEnvelopeAsync<ProductDto>(await adminClient.PostAsJsonAsync(
            "/api/v1/products",
            new CreateProductRequest($"ATM-B-{Guid.NewGuid():N}"[..16], "Atomic Item B", "Low stock item", "Peripherals", 40.00m, 1))))!.Data!;

        using var custClient = _factory.CreateClient();
        await _factory.LoginAsCustomerAsync(custClient);

        // Request 2 of pLow (only 1 in stock) -> 409 Conflict and pOk stock remains 8
        var failResp = await custClient.PostAsJsonAsync("/api/v1/orders", new CreateOrderRequest(
            [new OrderItemInputDto(pOk.Id, 2), new OrderItemInputDto(pLow.Id, 2)],
            DefaultAddress));
        Assert.Equal(HttpStatusCode.Conflict, failResp.StatusCode);
        var failBody = await EcomApiFactory.ReadEnvelopeAsync<object>(failResp);
        Assert.Equal("INSUFFICIENT_STOCK", failBody?.Error?.Code);

        var pOkCheck = (await EcomApiFactory.ReadEnvelopeAsync<ProductDto>(await custClient.GetAsync($"/api/v1/products/{pOk.Id}")))!.Data!;
        Assert.Equal(8, pOkCheck.Stock);

        // Valid order (>= $150 taxable -> free shipping) then cancel restores stock
        var okResp = await custClient.PostAsJsonAsync("/api/v1/orders", new CreateOrderRequest(
            [new OrderItemInputDto(pOk.Id, 1)],
            DefaultAddress));
        Assert.Equal(HttpStatusCode.Created, okResp.StatusCode);
        var order = (await EcomApiFactory.ReadEnvelopeAsync<OrderDto>(okResp))!.Data!;
        Assert.Equal(0.00m, order.ShippingAmount);

        var pOkDeducted = (await EcomApiFactory.ReadEnvelopeAsync<ProductDto>(await custClient.GetAsync($"/api/v1/products/{pOk.Id}")))!.Data!;
        Assert.Equal(7, pOkDeducted.Stock);

        var cancelResp = await custClient.PostAsync($"/api/v1/orders/{order.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);
        var cancelled = (await EcomApiFactory.ReadEnvelopeAsync<OrderDto>(cancelResp))!.Data!;
        Assert.Equal("Cancelled", cancelled.Status);

        var pOkRestored = (await EcomApiFactory.ReadEnvelopeAsync<ProductDto>(await custClient.GetAsync($"/api/v1/products/{pOk.Id}")))!.Data!;
        Assert.Equal(8, pOkRestored.Stock);
    }

    [Fact]
    public async Task Payment_Confirm_Webhook_Idempotency_Transitions_And_Refund_Work()
    {
        using var custClient = _factory.CreateClient();
        await _factory.LoginAsCustomerAsync(custClient);

        // Order 1: confirm fail then succeed
        var order1Resp = await custClient.PostAsJsonAsync("/api/v1/orders", new CreateOrderRequest(
            [new OrderItemInputDto(Guid.Parse("aaaa0008-0000-0000-0000-000000000008"), 1)],
            DefaultAddress));
        Assert.Equal(HttpStatusCode.Created, order1Resp.StatusCode);
        var order1 = (await EcomApiFactory.ReadEnvelopeAsync<OrderDto>(order1Resp))!.Data!;

        var intent1Resp = await custClient.PostAsJsonAsync("/api/v1/payments/intent",
            new CreatePaymentIntentRequest(order1.Id));
        Assert.Equal(HttpStatusCode.Created, intent1Resp.StatusCode);
        var intent1 = (await EcomApiFactory.ReadEnvelopeAsync<PaymentDto>(intent1Resp))!.Data!;

        var failConfirm = await custClient.PostAsJsonAsync("/api/v1/payments/confirm",
            new ConfirmPaymentRequest(intent1.ProviderIntentId, "Visa", "4242", "fail"));
        Assert.Equal(HttpStatusCode.OK, failConfirm.StatusCode);
        Assert.Equal("Failed", (await EcomApiFactory.ReadEnvelopeAsync<PaymentDto>(failConfirm))!.Data!.Status);

        var okConfirm = await custClient.PostAsJsonAsync("/api/v1/payments/confirm",
            new ConfirmPaymentRequest(intent1.ProviderIntentId, "Visa", "4242", "succeed"));
        Assert.Equal(HttpStatusCode.OK, okConfirm.StatusCode);
        var succeededPayment = (await EcomApiFactory.ReadEnvelopeAsync<PaymentDto>(okConfirm))!.Data!;
        Assert.Equal("Succeeded", succeededPayment.Status);

        // Admin transitions order1 Paid -> Processing -> Shipped -> Delivered, and invalid transition -> 409
        using var adminClient = _factory.CreateClient();
        await _factory.LoginAsAdminAsync(adminClient);

        Assert.Equal(HttpStatusCode.OK, (await adminClient.PatchAsJsonAsync(
            $"/api/v1/orders/{order1.Id}/status", new UpdateOrderStatusRequest("Processing"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PatchAsJsonAsync(
            $"/api/v1/orders/{order1.Id}/status", new UpdateOrderStatusRequest("Shipped"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PatchAsJsonAsync(
            $"/api/v1/orders/{order1.Id}/status", new UpdateOrderStatusRequest("Delivered"))).StatusCode);

        var invalidTransition = await adminClient.PatchAsJsonAsync(
            $"/api/v1/orders/{order1.Id}/status", new UpdateOrderStatusRequest("Pending"));
        Assert.Equal(HttpStatusCode.Conflict, invalidTransition.StatusCode);

        // Partial then remaining refund by Admin; over-refund -> 400
        var partialRefund = await adminClient.PostAsJsonAsync(
            $"/api/v1/payments/{succeededPayment.Id}/refund", new RefundPaymentRequest(10.00m, "partial"));
        Assert.Equal(HttpStatusCode.OK, partialRefund.StatusCode);
        Assert.Equal("PartiallyRefunded", (await EcomApiFactory.ReadEnvelopeAsync<PaymentDto>(partialRefund))!.Data!.Status);

        var overRefund = await adminClient.PostAsJsonAsync(
            $"/api/v1/payments/{succeededPayment.Id}/refund", new RefundPaymentRequest(99999m, "too_much"));
        Assert.Equal(HttpStatusCode.BadRequest, overRefund.StatusCode);

        var finalRefund = await adminClient.PostAsJsonAsync(
            $"/api/v1/payments/{succeededPayment.Id}/refund", new RefundPaymentRequest(null, "rest"));
        Assert.Equal(HttpStatusCode.OK, finalRefund.StatusCode);
        Assert.Equal("Refunded", (await EcomApiFactory.ReadEnvelopeAsync<PaymentDto>(finalRefund))!.Data!.Status);

        // Order 2: test HMAC-SHA256 webhook signature verification + idempotent replay
        var order2Resp = await custClient.PostAsJsonAsync("/api/v1/orders", new CreateOrderRequest(
            [new OrderItemInputDto(Guid.Parse("aaaa0007-0000-0000-0000-000000000007"), 1)],
            DefaultAddress));
        var order2 = (await EcomApiFactory.ReadEnvelopeAsync<OrderDto>(order2Resp))!.Data!;
        var intent2 = (await EcomApiFactory.ReadEnvelopeAsync<PaymentDto>(await custClient.PostAsJsonAsync(
            "/api/v1/payments/intent", new CreatePaymentIntentRequest(order2.Id))))!.Data!;

        var webhookBody = JsonSerializer.Serialize(new
        {
            eventId = $"evt_{Guid.NewGuid():N}",
            eventType = "payment_intent.succeeded",
            providerIntentId = intent2.ProviderIntentId
        });

        // Invalid signature -> 401
        using var anonClient = _factory.CreateClient();
        var badSigReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhook");
        badSigReq.Headers.Add("X-Webhook-Signature", "sha256=deadbeef");
        badSigReq.Content = new StringContent(webhookBody, Encoding.UTF8, "application/json");
        var badSigResp = await anonClient.SendAsync(badSigReq);
        Assert.Equal(HttpStatusCode.Unauthorized, badSigResp.StatusCode);

        // Sign via demo endpoint, then deliver twice
        var signResp = await custClient.PostAsync(
            "/api/v1/payments/webhook/sign-demo",
            new StringContent(webhookBody, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, signResp.StatusCode);
        var signature = (await EcomApiFactory.ReadEnvelopeAsync<JsonElement>(signResp))!
            .Data.GetProperty("signature").GetString()!;

        var whReq1 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhook");
        whReq1.Headers.Add("X-Webhook-Signature", signature);
        whReq1.Content = new StringContent(webhookBody, Encoding.UTF8, "application/json");
        var whResp1 = await anonClient.SendAsync(whReq1);
        Assert.Equal(HttpStatusCode.OK, whResp1.StatusCode);
        Assert.True((await EcomApiFactory.ReadEnvelopeAsync<JsonElement>(whResp1))!.Data.GetProperty("processed").GetBoolean());

        var whReq2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhook");
        whReq2.Headers.Add("X-Webhook-Signature", signature);
        whReq2.Content = new StringContent(webhookBody, Encoding.UTF8, "application/json");
        var whResp2 = await anonClient.SendAsync(whReq2);
        Assert.Equal(HttpStatusCode.OK, whResp2.StatusCode);
        Assert.False((await EcomApiFactory.ReadEnvelopeAsync<JsonElement>(whResp2))!.Data.GetProperty("processed").GetBoolean());

        var order2After = (await EcomApiFactory.ReadEnvelopeAsync<OrderDto>(await custClient.GetAsync($"/api/v1/orders/{order2.Id}")))!.Data!;
        Assert.Equal("Paid", order2After.Status);
    }
}
