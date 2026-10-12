using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MyApp.Auth;

namespace MyApp.Controllers;

/// <summary>
/// Staff sign-in. A successful login sets an HttpOnly cookie; every staff-only
/// endpoint ([Authorize]) rejects requests without it with 401. See Program.cs
/// for the cookie settings.
/// </summary>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly StaffStore _staff;

    public AuthController(StaffStore staff)
    {
        _staff = staff;
    }

    [HttpPost("login")]
    [EnableRateLimiting(RateLimitPolicies.Login)]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        var account = _staff.ValidateCredentials(request.Username.Trim(), request.Password);
        if (account is null)
        {
            // Same message for unknown username and wrong password, so guesses reveal nothing.
            return Unauthorized(new { message = "Incorrect username or password." });
        }

        await SignInAsync(account);
        return Ok(ToResponse(account));
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    /// <summary>Lets admin.html check whether the browser already has a valid staff session.</summary>
    [Authorize]
    [HttpGet("me")]
    public IActionResult Me()
    {
        var account = _staff.FindByUsername(User.Identity!.Name!);
        return account is null ? Unauthorized() : Ok(ToResponse(account));
    }

    [Authorize]
    [HttpPut("credentials")]
    [EnableRateLimiting(RateLimitPolicies.Login)]
    public async Task<IActionResult> ChangeCredentials(ChangeCredentialsRequest request)
    {
        var (account, error) = _staff.ChangeCredentials(
            User.Identity!.Name!, request.CurrentPassword, request.NewUsername.Trim(), request.NewPassword ?? string.Empty);
        if (account is null)
        {
            return BadRequest(new { message = error });
        }

        // Re-issue the cookie with the new username and security stamp.
        await SignInAsync(account);
        return Ok(ToResponse(account));
    }

    private Task SignInAsync(StaffAccount account)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.Name, account.Username),
            new Claim(ClaimTypes.Role, account.Role),
            new Claim(StaffStore.SecurityStampClaim, account.SecurityStamp),
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        return HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
    }

    private static object ToResponse(StaffAccount account) =>
        new { username = account.Username, displayName = account.DisplayName, role = account.Role };
}

public record LoginRequest([Required] string Username, [Required] string Password);

public record ChangeCredentialsRequest(
    [Required] string CurrentPassword,
    [Required, StringLength(50, MinimumLength = 3), RegularExpression(@"^[A-Za-z0-9._-]+$",
        ErrorMessage = "Username can only contain letters, numbers, dots, dashes, and underscores.")]
    string NewUsername,
    [StringLength(100, MinimumLength = 8, ErrorMessage = "New password must be at least 8 characters.")]
    string? NewPassword);
