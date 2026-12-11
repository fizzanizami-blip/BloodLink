using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using BloodLink.Domain.Identity;
using BloodLink.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BloodLink.Api.Authentication;

internal static class AuthEndpoints
{
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(30);

    internal static void MapBloodLinkAuthentication(this WebApplication app)
    {
        var routes = app.MapGroup("/api/auth");
        routes.MapPost("/register", RegisterAsync).RequireRateLimiting("auth");
        routes.MapPost("/login", LoginAsync).RequireRateLimiting("auth");
        routes.MapPost("/refresh", RefreshAsync).RequireRateLimiting("auth");
        routes.MapPost("/logout", LogoutAsync).RequireRateLimiting("auth");
        routes.MapGet("/me", GetProfileAsync).RequireAuthorization();
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRequest request, BloodLinkDbContext db, IPasswordHasher<User> hasher,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim() ?? "";
        var displayName = request.DisplayName?.Trim() ?? "";
        var role = request.Role?.Trim() ?? "";
        if (!IsValidEmail(email) || displayName.Length is < 1 or > 120 ||
            request.Password is null || request.Password.Length is < 12 or > 128 ||
            role is not ("Donor" or "Requester"))
        {
            return Results.BadRequest(new { error = "Provide an email, a display name, a password of 12–128 characters, and the Donor or Requester role." });
        }

        if (string.Equals(email, AdminProvisioning.Email, StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new { error = "This email is reserved for system administration." });

        var roleId = await db.Roles.Where(item => item.Code == role)
            .Select(item => item.Id).SingleAsync(cancellationToken);
        var user = new User
        {
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            DisplayName = displayName,
            PasswordHash = "",
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        };
        user.PasswordHash = hasher.HashPassword(user, request.Password);
        user.Roles.Add(new UserRole { RoleId = roleId });
        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Results.Conflict(new { error = "An account already exists for this email address." });
        }

        return Results.Created("/api/auth/me", new Profile(user.Id, user.Email, user.DisplayName, [role]));
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request, HttpContext http, BloodLinkDbContext db, IPasswordHasher<User> hasher,
        JwtTokens jwt, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (jwt.SigningKey is null)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        var email = request.Email?.Trim() ?? "";
        if (!IsValidEmail(email) || request.Password is null || request.Password.Length is < 1 or > 128)
            return Results.Unauthorized();

        var normalizedEmail = email.ToUpperInvariant();
        var user = await db.Users.Include(item => item.Roles).ThenInclude(item => item.Role)
            .SingleOrDefaultAsync(item => item.NormalizedEmail == normalizedEmail, cancellationToken);
        if (user is null)
            return Results.Unauthorized();

        var verification = hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verification == PasswordVerificationResult.Failed || user.IsSuspended)
            return Results.Unauthorized();

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            user.PasswordHash = hasher.HashPassword(user, request.Password);

        var now = clock.GetUtcNow().UtcDateTime;
        var secret = CreateSession(db, user.Id, Guid.NewGuid(), now, now.Add(SessionLifetime));
        await db.SaveChangesAsync(cancellationToken);
        return SessionResponse(http, jwt, user, secret, now);
    }

    private static async Task<IResult> RefreshAsync(
        RefreshRequest request, HttpContext http, BloodLinkDbContext db, JwtTokens jwt,
        TimeProvider clock, CancellationToken cancellationToken)
    {
        if (jwt.SigningKey is null)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        if (!TryHashToken(request.RefreshToken, out var hash))
            return Results.Unauthorized();

        var now = clock.GetUtcNow().UtcDateTime;
        var session = await db.RefreshSessions.AsNoTracking()
            .Include(item => item.User).ThenInclude(item => item.Roles).ThenInclude(item => item.Role)
            .SingleOrDefaultAsync(item => item.TokenHash == hash, cancellationToken);

        if (session is null || session.ExpiresAtUtc <= now || session.User.IsSuspended)
            return Results.Unauthorized();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Claim this token once. A concurrent replay revokes the entire session family.
        var consumed = await db.RefreshSessions.Where(item => item.Id == session.Id && item.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.RevokedAtUtc, now), cancellationToken);

        if (consumed == 0)
        {
            await RevokeFamilyAsync(db, session.FamilyId, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.Unauthorized();
        }

        var secret = CreateSession(db, session.UserId, session.FamilyId, now, session.ExpiresAtUtc);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return SessionResponse(http, jwt, session.User, secret, now);
    }

    private static async Task<IResult> LogoutAsync(
        RefreshRequest request, BloodLinkDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (TryHashToken(request.RefreshToken, out var hash))
        {
            var family = await db.RefreshSessions.Where(item => item.TokenHash == hash)
                .Select(item => (Guid?)item.FamilyId).SingleOrDefaultAsync(cancellationToken);
            if (family is { } familyId)
                await RevokeFamilyAsync(db, familyId, clock.GetUtcNow().UtcDateTime, cancellationToken);
        }

        return Results.NoContent();
    }

    private static async Task<IResult> GetProfileAsync(
        ClaimsPrincipal principal, BloodLinkDbContext db, CancellationToken cancellationToken)
    {
        if (!long.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub),
                NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
            return Results.Unauthorized();

        var user = await db.Users.AsNoTracking().Include(item => item.Roles).ThenInclude(item => item.Role)
            .SingleOrDefaultAsync(item => item.Id == userId && !item.IsSuspended, cancellationToken);
        return user is null
            ? Results.Unauthorized()
            : Results.Ok(new Profile(user.Id, user.Email, user.DisplayName,
                user.Roles.Select(item => item.Role.Code).Order().ToArray()));
    }

    private static bool IsValidEmail(string email) =>
        email.Length <= 254 && MailAddress.TryCreate(email, out var address) &&
        string.Equals(address.Address, email, StringComparison.Ordinal);

    private static string CreateSession(BloodLinkDbContext db, long userId, Guid familyId, DateTime now, DateTime expires)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        db.RefreshSessions.Add(new RefreshSession
        {
            UserId = userId,
            FamilyId = familyId,
            TokenHash = HashToken(token),
            CreatedAtUtc = now,
            ExpiresAtUtc = expires
        });
        return token;
    }

    private static bool TryHashToken(string? token, out string hash)
    {
        hash = "";
        if (token is null || token.Length != 64 || !token.All(Uri.IsHexDigit))
            return false;

        hash = HashToken(token);
        return true;
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

    private static Task<int> RevokeFamilyAsync(BloodLinkDbContext db, Guid familyId, DateTime now,
        CancellationToken cancellationToken) =>
        db.RefreshSessions.Where(item => item.FamilyId == familyId && item.RevokedAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.RevokedAtUtc, now), cancellationToken);

    private static IResult SessionResponse(HttpContext http, JwtTokens jwt, User user, string secret, DateTime now)
    {
        http.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new
        {
            accessToken = jwt.Create(user, now),
            refreshToken = secret,
            tokenType = "Bearer",
            expiresIn = (int)JwtTokens.Lifetime.TotalSeconds
        });
    }

    internal sealed record RegisterRequest(string? Email, string? DisplayName, string? Password, string? Role);
    internal sealed record LoginRequest(string? Email, string? Password);
    internal sealed record RefreshRequest(string? RefreshToken);
    internal sealed record Profile(long Id, string Email, string DisplayName, string[] Roles);
}
