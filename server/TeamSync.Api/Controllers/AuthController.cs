using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using TeamSync.Api.DTOs;
using TeamSync.Api.Models;
using TeamSync.Api.Services;

namespace TeamSync.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ITokenService _tokenService;

    private static readonly string[] AvatarPalette =
        { "#6366F1", "#22D3EE", "#F59E0B", "#34D399", "#F472B6", "#A78BFA", "#FB7185" };

    public AuthController(UserManager<ApplicationUser> userManager, ITokenService tokenService)
    {
        _userManager = userManager;
        _tokenService = tokenService;
    }

    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password) || string.IsNullOrWhiteSpace(request.DisplayName))
            return BadRequest(new { error = "Email, password and display name are all required." });

        var existing = await _userManager.FindByEmailAsync(request.Email);
        if (existing != null) return Conflict(new { error = "An account with this email already exists." });

        var user = new ApplicationUser
        {
            UserName = request.Email,
            Email = request.Email,
            DisplayName = request.DisplayName,
            AvatarColor = AvatarPalette[Math.Abs(request.Email.GetHashCode()) % AvatarPalette.Length]
        };

        var result = await _userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
            return BadRequest(new { error = string.Join(" ", result.Errors.Select(e => e.Description)) });

        var (token, expiresAtUtc) = _tokenService.GenerateToken(user);
        return Ok(new AuthResponse(token, expiresAtUtc, ToDto(user)));
    }

    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user == null) return Unauthorized(new { error = "Invalid email or password." });

        var valid = await _userManager.CheckPasswordAsync(user, request.Password);
        if (!valid) return Unauthorized(new { error = "Invalid email or password." });

        user.LastSeenUtc = DateTime.UtcNow;
        await _userManager.UpdateAsync(user);

        var (token, expiresAtUtc) = _tokenService.GenerateToken(user);
        return Ok(new AuthResponse(token, expiresAtUtc, ToDto(user)));
    }

    private static UserDto ToDto(ApplicationUser u) => new(u.Id, u.Email!, u.DisplayName, u.AvatarColor);
}
