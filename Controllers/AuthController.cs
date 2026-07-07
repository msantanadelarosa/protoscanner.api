using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProtoScanner.Api.Contracts;
using ProtoScanner.Api.Data;
using ProtoScanner.Api.Domain;
using ProtoScanner.Api.Services;

namespace ProtoScanner.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(AppDbContext db, IPasswordHasher<AppUser> hasher, JwtService jwt) : ControllerBase
{
    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(x => x.Email == email)) return Conflict(new { message = "El correo ya está registrado." });
        var user = new AppUser { Email = email, FullName = request.FullName.Trim() };
        user.PasswordHash = hasher.HashPassword(user, request.Password);
        user.Roles.Add(new UserRole { Role = await db.Users.AnyAsync() ? Roles.Assistant : Roles.Admin });
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return await IssueTokens(user);
    }

    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await db.Users.Include(x => x.Roles).FirstOrDefaultAsync(x => x.Email == email);
        if (user is null || !user.IsActive ||
            hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
            return Unauthorized(new { message = "Credenciales inválidas." });
        user.LastSignInAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return await IssueTokens(user);
    }

    [HttpPost("refresh")]
    public async Task<ActionResult<AuthResponse>> Refresh(RefreshRequest request)
    {
        var hash = jwt.Hash(request.RefreshToken);
        var current = await db.RefreshTokens.FirstOrDefaultAsync(x => x.TokenHash == hash);
        if (current is null || !current.IsActive) return Unauthorized();
        var user = await db.Users.Include(x => x.Roles).FirstOrDefaultAsync(x => x.Id == current.UserId && x.IsActive);
        if (user is null) return Unauthorized();
        current.RevokedAt = DateTime.UtcNow;
        return await IssueTokens(user, current);
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var user = await CurrentUser();
        return user is null
            ? Unauthorized()
            : Ok(new { user = Map(user), roles = user.Roles.Select(x => x.Role).ToArray() });
    }

    private async Task<AuthResponse> IssueTokens(AppUser user, RefreshToken? replaced = null)
    {
        if (!db.Entry(user).Collection(x => x.Roles).IsLoaded) await db.Entry(user).Collection(x => x.Roles).LoadAsync();
        var roles = user.Roles.Select(x => x.Role).ToArray();
        var (access, expires) = jwt.CreateAccessToken(user, roles);
        var refresh = jwt.CreateRefreshToken();
        var token = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = jwt.Hash(refresh),
            ExpiresAt = DateTime.UtcNow.AddDays(jwt.RefreshTokenDays)
        };
        db.RefreshTokens.Add(token);
        if (replaced is not null) replaced.ReplacedByTokenHash = token.TokenHash;
        await db.SaveChangesAsync();
        return new AuthResponse(access, refresh, expires, Map(user), roles);
    }

    private async Task<AppUser?> CurrentUser()
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(value, out var id)
            ? await db.Users.Include(x => x.Roles).FirstOrDefaultAsync(x => x.Id == id)
            : null;
    }
    private static UserResponse Map(AppUser user) => new(user.Id, user.Email, user.FullName);
}
