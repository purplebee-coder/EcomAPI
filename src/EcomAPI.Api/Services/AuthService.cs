using EcomAPI.Api.Data;
using EcomAPI.Api.DTOs;
using EcomAPI.Api.Middleware;
using EcomAPI.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace EcomAPI.Api.Services;

public interface IAuthService
{
    Task<AuthResultDto> RegisterAsync(RegisterRequest request, CancellationToken ct = default);
    Task<AuthResultDto> LoginAsync(LoginRequest request, CancellationToken ct = default);
    Task<AuthResultDto> RefreshAsync(RefreshTokenRequest request, CancellationToken ct = default);
    Task LogoutAsync(RefreshTokenRequest request, CancellationToken ct = default);
    Task<UserDto> GetProfileAsync(Guid userId, CancellationToken ct = default);
}

public class AuthService : IAuthService
{
    private readonly AppDbContext _db;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IJwtService _jwtService;

    public AuthService(AppDbContext db, IPasswordHasher passwordHasher, IJwtService jwtService)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _jwtService = jwtService;
    }

    public async Task<AuthResultDto> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Email == normalizedEmail, ct))
        {
            throw new ConflictException("EMAIL_EXISTS", "An account with this email already exists.");
        }

        var user = new User
        {
            Name = request.Name.Trim(),
            Email = normalizedEmail,
            PasswordHash = _passwordHasher.Hash(request.Password),
            Role = UserRole.Customer
        };

        _db.Users.Add(user);
        var tokens = await IssueTokenPairAsync(user, ct);
        await _db.SaveChangesAsync(ct);

        return new AuthResultDto(MapUser(user, 0), tokens);
    }

    public async Task<AuthResultDto> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);

        if (user is null || !_passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            throw new UnauthorizedException("INVALID_CREDENTIALS", "Invalid email or password.");
        }

        var orderCount = await _db.Orders.CountAsync(o => o.UserId == user.Id, ct);
        var tokens = await IssueTokenPairAsync(user, ct);
        await _db.SaveChangesAsync(ct);

        return new AuthResultDto(MapUser(user, orderCount), tokens);
    }

    public async Task<AuthResultDto> RefreshAsync(RefreshTokenRequest request, CancellationToken ct = default)
    {
        var tokenHash = _jwtService.HashToken(request.RefreshToken);
        var stored = await _db.RefreshTokens
            .Include(r => r.User)
            .FirstOrDefaultAsync(r => r.TokenHash == tokenHash, ct);

        if (stored is null)
        {
            throw new UnauthorizedException("INVALID_REFRESH_TOKEN", "Refresh token was not recognized.");
        }

        if (stored.RevokedAt is not null)
        {
            // Reuse detection: revoke all active refresh tokens for this user
            var activeTokens = await _db.RefreshTokens
                .Where(r => r.UserId == stored.UserId && r.RevokedAt == null)
                .ToListAsync(ct);
            foreach (var token in activeTokens)
            {
                token.RevokedAt = DateTime.UtcNow;
            }
            await _db.SaveChangesAsync(ct);
            throw new UnauthorizedException("REFRESH_TOKEN_REUSED", "Refresh token has already been used or revoked.");
        }

        if (stored.ExpiresAt <= DateTime.UtcNow)
        {
            throw new UnauthorizedException("REFRESH_TOKEN_EXPIRED", "Refresh token has expired.");
        }

        stored.RevokedAt = DateTime.UtcNow;
        var orderCount = await _db.Orders.CountAsync(o => o.UserId == stored.UserId, ct);
        var tokens = await IssueTokenPairAsync(stored.User, ct);
        await _db.SaveChangesAsync(ct);

        return new AuthResultDto(MapUser(stored.User, orderCount), tokens);
    }

    public async Task LogoutAsync(RefreshTokenRequest request, CancellationToken ct = default)
    {
        var tokenHash = _jwtService.HashToken(request.RefreshToken);
        var stored = await _db.RefreshTokens.FirstOrDefaultAsync(r => r.TokenHash == tokenHash, ct);
        if (stored is not null && stored.RevokedAt is null)
        {
            stored.RevokedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }
    }

    public async Task<UserDto> GetProfileAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new NotFoundException("USER_NOT_FOUND", "User account not found.");

        var orderCount = await _db.Orders.CountAsync(o => o.UserId == userId, ct);
        return MapUser(user, orderCount);
    }

    private async Task<TokenPairDto> IssueTokenPairAsync(User user, CancellationToken ct)
    {
        var (accessToken, expiresAtUtc, expiresInSeconds) = _jwtService.GenerateAccessToken(user);
        var (rawRefresh, refreshHash, refreshExpiresAt) = _jwtService.GenerateRefreshToken();

        await _db.RefreshTokens.AddAsync(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = refreshHash,
            ExpiresAt = refreshExpiresAt
        }, ct);

        return new TokenPairDto(accessToken, rawRefresh, "Bearer", expiresInSeconds, expiresAtUtc);
    }

    private static UserDto MapUser(User user, int orderCount) =>
        new(user.Id, user.Name, user.Email, user.Role.ToString(), user.CreatedAt, orderCount);
}
