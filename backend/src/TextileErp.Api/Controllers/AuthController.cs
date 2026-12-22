using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TextileErp.Application.Auth;

namespace TextileErp.Api.Controllers;

[Route("api/v1/auth")]
public class AuthController(AuthService auth) : ApiController
{
    [AllowAnonymous, HttpPost("login"), EnableRateLimiting("login")]
    public Task<AuthResponse> Login(LoginRequest req, CancellationToken ct) => auth.LoginAsync(req, ct);

    [AllowAnonymous, HttpPost("refresh")]
    public Task<AuthResponse> Refresh(RefreshRequest req, CancellationToken ct) => auth.RefreshAsync(req, ct);

    [AllowAnonymous, HttpPost("logout")]
    public async Task<IActionResult> Logout(RefreshRequest req, CancellationToken ct)
    {
        await auth.LogoutAsync(req, ct);
        return NoContent();
    }

    [HttpGet("me")]
    public Task<UserProfile> Me(CancellationToken ct) => auth.MeAsync(ct);

    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest req, CancellationToken ct)
    {
        await auth.ChangePasswordAsync(req, ct);
        return NoContent();
    }
}
