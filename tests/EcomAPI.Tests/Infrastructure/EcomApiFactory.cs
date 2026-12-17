using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EcomAPI.Api.Data;
using EcomAPI.Api.DTOs;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EcomAPI.Tests.Infrastructure;

public sealed class EcomApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(
        Path.GetTempPath(),
        $"ecomapi-tests-{Guid.NewGuid():N}.db");

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={_dbPath}");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options =>
                options.UseSqlite($"Data Source={_dbPath}"));
        });
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try
            {
                File.Delete(_dbPath);
            }
            catch
            {
                // Best-effort cleanup of temp SQLite file
            }
        }
    }

    public async Task<AuthResultDto> LoginAsAsync(HttpClient client, string email, string password)
    {
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
        response.EnsureSuccessStatusCode();
        var envelope = await ReadEnvelopeAsync<AuthResultDto>(response);
        Assert.NotNull(envelope?.Data);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", envelope!.Data!.Tokens.AccessToken);
        return envelope.Data!;
    }

    public Task<AuthResultDto> LoginAsAdminAsync(HttpClient client) =>
        LoginAsAsync(client, "admin@ecomapi.dev", "Admin@123");

    public Task<AuthResultDto> LoginAsCustomerAsync(HttpClient client) =>
        LoginAsAsync(client, "alex@ecomapi.dev", "Customer@123");

    public static async Task<ApiResponse<T>?> ReadEnvelopeAsync<T>(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<ApiResponse<T>>(JsonOptions);
}
