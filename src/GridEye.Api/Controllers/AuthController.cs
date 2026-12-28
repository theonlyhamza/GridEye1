using System.ComponentModel.DataAnnotations;
using GridEye.Api.Auth;
using GridEye.Core.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace GridEye.Api.Controllers;

public sealed record LoginRequest([Required, StringLength(256)] string UserName, [Required, StringLength(128)] string Password);
public sealed record ChangePasswordRequest([Required, StringLength(128)] string CurrentPassword, [Required, StringLength(128)] string NewPassword);

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly StaffAccounts _accounts;

    public AuthController(StaffAccounts accounts) => _accounts = accounts;

    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        var user = await _accounts.CheckPasswordAsync(request.UserName, request.Password, cancellationToken);
        if (user is null)
            return Problem(statusCode: StatusCodes.Status401Unauthorized,
                title: "Wrong username or password, or the account is temporarily locked.");

        await SignInAsync(user);
        return Ok(Describe(user));
    }

    [HttpGet("me")]
    public IActionResult Me() => Ok(Describe(CurrentUser()));

    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var user = CurrentUser();
        var error = await _accounts.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword, cancellationToken);
        if (error is not null)
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: error);

        await SignInAsync(user); // other sessions end, this one continues
        return Ok(Describe(user));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    private StaffUser CurrentUser() => (StaffUser)HttpContext.Items[nameof(StaffUser)]!;

    private Task SignInAsync(StaffUser user) => HttpContext.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme, StaffAccounts.CreatePrincipal(user));

    private static object Describe(StaffUser user) =>
        new { userName = user.UserName, fullName = user.FullName, mustChangePassword = user.MustChangePassword };
}
