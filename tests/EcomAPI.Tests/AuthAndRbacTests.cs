using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EcomAPI.Api.DTOs;
using EcomAPI.Tests.Infrastructure;

namespace EcomAPI.Tests;

public class AuthAndRbacTests : IClassFixture<EcomApiFactory>
{
    private readonly EcomApiFactory _factory;

    public AuthAndRbacTests(EcomApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Health_And_Playground_Root_Are_Available()
    {
        using var client = _factory.CreateClient();

        var health = await client.GetAsync("/api/v1/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        var healthBody = await EcomApiFactory.ReadEnvelopeAsync<JsonElement>(health);
        Assert.True(healthBody?.Success);
        Assert.Equal("Healthy", healthBody!.Data.GetProperty("status").GetString());
        Assert.True(healthBody.Data.GetProperty("activeProducts").GetInt32() >= 8);

        var root = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, root.StatusCode);
        var html = await root.Content.ReadAsStringAsync();
        Assert.Contains("EcomAPI", html);

        var swagger = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, swagger.StatusCode);
        var swaggerJson = await swagger.Content.ReadAsStringAsync();
        Assert.Contains("/api/v1/orders", swaggerJson);
    }

    [Fact]
    public async Task Register_DuplicateEmail_Login_And_Me_Flow_Works()
    {
        using var client = _factory.CreateClient();

        // Unauthenticated /me returns standardized 401 envelope
        var unauth = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);
        var unauthBody = await EcomApiFactory.ReadEnvelopeAsync<object>(unauth);
        Assert.False(unauthBody?.Success);
        Assert.Equal("UNAUTHORIZED", unauthBody?.Error?.Code);

        var email = $"user-{Guid.NewGuid():N}@ecomapi.dev";
        var registerResp = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest("Taylor Swift", email, "Secret@123"));
        Assert.Equal(HttpStatusCode.Created, registerResp.StatusCode);

        var registered = await EcomApiFactory.ReadEnvelopeAsync<AuthResultDto>(registerResp);
        Assert.True(registered?.Success);
        Assert.Equal("Customer", registered!.Data!.User.Role);
        Assert.False(string.IsNullOrWhiteSpace(registered.Data.Tokens.AccessToken));

        // Duplicate email -> 409 Conflict
        var dupResp = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest("Taylor Dup", email, "Secret@123"));
        Assert.Equal(HttpStatusCode.Conflict, dupResp.StatusCode);
        var dupBody = await EcomApiFactory.ReadEnvelopeAsync<object>(dupResp);
        Assert.Equal("EMAIL_EXISTS", dupBody?.Error?.Code);

        // Wrong password -> 401
        var badLogin = await client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(email, "WrongPassword!"));
        Assert.Equal(HttpStatusCode.Unauthorized, badLogin.StatusCode);

        // Valid login + /me
        await _factory.LoginAsAsync(client, email, "Secret@123");
        var meResp = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);
        var meBody = await EcomApiFactory.ReadEnvelopeAsync<UserDto>(meResp);
        Assert.Equal(email, meBody?.Data?.Email);
    }

    [Fact]
    public async Task Refresh_Rotation_ReuseDetection_And_Logout_Work()
    {
        using var client = _factory.CreateClient();
        var email = $"rotate-{Guid.NewGuid():N}@ecomapi.dev";
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest("Token Rotator", email, "Rotate@123"));
        var initial = (await EcomApiFactory.ReadEnvelopeAsync<AuthResultDto>(reg))!.Data!;

        // Rotate refresh token once -> succeeds and issues a new pair
        var rotateResp = await client.PostAsJsonAsync("/api/v1/auth/refresh",
            new RefreshTokenRequest(initial.Tokens.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, rotateResp.StatusCode);
        var rotated = (await EcomApiFactory.ReadEnvelopeAsync<AuthResultDto>(rotateResp))!.Data!;
        Assert.NotEqual(initial.Tokens.RefreshToken, rotated.Tokens.RefreshToken);

        // Replaying the old (already rotated) refresh token triggers reuse detection & revokes active tokens
        var replayResp = await client.PostAsJsonAsync("/api/v1/auth/refresh",
            new RefreshTokenRequest(initial.Tokens.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, replayResp.StatusCode);
        var replayBody = await EcomApiFactory.ReadEnvelopeAsync<object>(replayResp);
        Assert.Equal("REFRESH_TOKEN_REUSED", replayBody?.Error?.Code);

        // The newer rotated token was also revoked due to reuse detection
        var revokedResp = await client.PostAsJsonAsync("/api/v1/auth/refresh",
            new RefreshTokenRequest(rotated.Tokens.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, revokedResp.StatusCode);

        // Fresh login then logout revokes the refresh token
        var loggedIn = await _factory.LoginAsAsync(client, email, "Rotate@123");
        var logoutResp = await client.PostAsJsonAsync("/api/v1/auth/logout",
            new RefreshTokenRequest(loggedIn.Tokens.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, logoutResp.StatusCode);

        var afterLogout = await client.PostAsJsonAsync("/api/v1/auth/refresh",
            new RefreshTokenRequest(loggedIn.Tokens.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact]
    public async Task Customer_Is_Forbidden_From_Admin_Endpoints()
    {
        using var client = _factory.CreateClient();
        await _factory.LoginAsCustomerAsync(client);

        var createProduct = await client.PostAsJsonAsync("/api/v1/products",
            new CreateProductRequest("TST-001", "Blocked Item", "Should fail RBAC check", "Audio", 19.99m, 5));
        Assert.Equal(HttpStatusCode.Forbidden, createProduct.StatusCode);
        var forbiddenBody = await EcomApiFactory.ReadEnvelopeAsync<object>(createProduct);
        Assert.Equal("FORBIDDEN", forbiddenBody?.Error?.Code);

        var updateOrderStatus = await client.PatchAsJsonAsync(
            "/api/v1/orders/bbbb0001-0000-0000-0000-000000000001/status",
            new UpdateOrderStatusRequest("Processing"));
        Assert.Equal(HttpStatusCode.Forbidden, updateOrderStatus.StatusCode);

        var refundPayment = await client.PostAsJsonAsync(
            "/api/v1/payments/cccc0001-0000-0000-0000-000000000001/refund",
            new RefundPaymentRequest(10m, "test"));
        Assert.Equal(HttpStatusCode.Forbidden, refundPayment.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid.jwt.token");
        var invalidJwt = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, invalidJwt.StatusCode);
    }
}
