using System.Security.Claims;
using System.Security.Cryptography;
using GridEye.Core.Models;
using GridEye.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GridEye.Api.Auth;

/// <summary>Creating accounts, checking passwords and locking out guessing.</summary>
public sealed class StaffAccounts
{
    public const int MinPasswordLength = 10;
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    public const string StampClaim = "stamp";

    private static readonly PasswordHasher<StaffUser> Hasher = new();
    // Checked for unknown usernames so that response time does not reveal which accounts exist.
    private static readonly string DummyHash = Hasher.HashPassword(new StaffUser(), Guid.NewGuid().ToString());

    private readonly GridEyeDbContext _db;

    public StaffAccounts(GridEyeDbContext db) => _db = db;

    public Task<StaffUser?> FindAsync(string userName, CancellationToken ct = default)
    {
        var normalized = userName.Trim().ToUpperInvariant();
        return _db.StaffUsers.FirstOrDefaultAsync(u => u.NormalizedUserName == normalized, ct);
    }

    /// <summary>Returns the user on success, otherwise null. All failures look the same to the caller.</summary>
    public async Task<StaffUser?> CheckPasswordAsync(string userName, string password, CancellationToken ct = default)
    {
        var user = await FindAsync(userName, ct);
        if (user is null)
        {
            Hasher.VerifyHashedPassword(new StaffUser(), DummyHash, password);
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var matches = Hasher.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed;
        if (!user.IsActive || user.LockoutEnd > now) return null;

        if (!matches)
        {
            if (++user.AccessFailedCount >= MaxFailedAttempts)
            {
                user.LockoutEnd = now + LockoutDuration;
                user.AccessFailedCount = 0;
            }
            await _db.SaveChangesAsync(ct);
            return null;
        }

        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        user.LastLoginAtUtc = now.UtcDateTime;
        await _db.SaveChangesAsync(ct);
        return user;
    }

    /// <summary>Returns an error message, or null when the password was changed.</summary>
    public async Task<string?> ChangePasswordAsync(StaffUser user, string current, string next, CancellationToken ct = default)
    {
        if (Hasher.VerifyHashedPassword(user, user.PasswordHash, current) == PasswordVerificationResult.Failed)
            return "Current password is incorrect.";
        if (next.Length < MinPasswordLength)
            return $"New password must be at least {MinPasswordLength} characters.";
        if (next == current)
            return "New password must be different from the current one.";
        if (next.Contains(user.UserName, StringComparison.OrdinalIgnoreCase))
            return "New password must not contain your username.";

        SetPassword(user, next, mustChange: false);
        await _db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Creates an account and returns its one-time temporary password, or null if it already exists.</summary>
    public async Task<string?> CreateAsync(string userName, string fullName, CancellationToken ct = default)
    {
        userName = userName.Trim();
        if (await FindAsync(userName, ct) is not null) return null;

        var user = new StaffUser
        {
            UserName = userName,
            NormalizedUserName = userName.ToUpperInvariant(),
            FullName = fullName.Trim()
        };
        var password = NewTemporaryPassword();
        SetPassword(user, password, mustChange: true);
        _db.StaffUsers.Add(user);
        await _db.SaveChangesAsync(ct);
        return password;
    }

    public async Task<string?> ResetPasswordAsync(string userName, CancellationToken ct = default)
    {
        var user = await FindAsync(userName, ct);
        if (user is null) return null;

        var password = NewTemporaryPassword();
        SetPassword(user, password, mustChange: true);
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        await _db.SaveChangesAsync(ct);
        return password;
    }

    public async Task<bool> SetActiveAsync(string userName, bool active, CancellationToken ct = default)
    {
        var user = await FindAsync(userName, ct);
        if (user is null) return false;

        user.IsActive = active;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public static ClaimsPrincipal CreatePrincipal(StaffUser user) => new(new ClaimsIdentity(
        new[]
        {
            new Claim(ClaimTypes.Name, user.UserName),
            new Claim(StampClaim, user.SecurityStamp)
        },
        CookieAuthenticationDefaults.AuthenticationScheme));

    /// <summary>Runs on every request so disabled accounts and changed passwords take effect at once.</summary>
    public static async Task ValidateSessionAsync(CookieValidatePrincipalContext context)
    {
        var accounts = context.HttpContext.RequestServices.GetRequiredService<StaffAccounts>();
        var name = context.Principal?.Identity?.Name;
        var user = name is null ? null : await accounts.FindAsync(name);

        if (user is null || !user.IsActive || user.SecurityStamp != context.Principal!.FindFirstValue(StampClaim))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        context.HttpContext.Items[nameof(StaffUser)] = user;
    }

    private static void SetPassword(StaffUser user, string password, bool mustChange)
    {
        user.PasswordHash = Hasher.HashPassword(user, password);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.MustChangePassword = mustChange;
        user.PasswordChangedAtUtc = DateTime.UtcNow;
    }

    // No look-alike characters, because these are copied by hand.
    private static string NewTemporaryPassword() =>
        RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789", 14);
}
