using EcomAPI.Api.Data;
using EcomAPI.Api.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EcomAPI.Api.Controllers;

[ApiController]
[Route("api/v1/health")]
[Produces("application/json")]
public class HealthController : ControllerBase
{
    private readonly AppDbContext _db;

    public HealthController(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>Verify API availability, database connectivity, and seeded resource counts.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHealth(CancellationToken ct)
    {
        var canConnect = await _db.Database.CanConnectAsync(ct);
        var productCount = await _db.Products.CountAsync(p => p.IsActive, ct);
        var orderCount = await _db.Orders.CountAsync(ct);

        return Ok(new ApiResponse<object>(true, new
        {
            status = canConnect ? "Healthy" : "Degraded",
            service = "EcomAPI (.NET 10 / ASP.NET Core)",
            database = canConnect ? "Connected (SQLite EF Core)" : "Disconnected",
            activeProducts = productCount,
            totalOrders = orderCount,
            timestampUtc = DateTime.UtcNow
        }));
    }
}
