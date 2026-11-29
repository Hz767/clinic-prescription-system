using Clinic.Api.Auth;
using Clinic.Application.Interfaces;
using Clinic.Shared.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Clinic.Api.Controllers;

/// <summary>
/// 认证控制器。Phase 1 接入 Clinic.Application 的 AuthService 完成真实校验：
/// PBKDF2 密码校验、账户锁定、失败计数与审计日志均由内核 AuthService 负责，
/// 校验通过后由本控制器签发 JWT 访问令牌。
/// </summary>
[ApiController]
[Route("api/auth")]
[EnableRateLimiting("auth")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _auth;
    private readonly IUserSession _session;
    private readonly JwtTokenFactory _tokenFactory;
    private readonly JwtOptions _options;

    public AuthController(
        IAuthService auth,
        IUserSession session,
        JwtTokenFactory tokenFactory,
        IOptions<JwtOptions> options)
    {
        _auth = auth;
        _session = session;
        _tokenFactory = tokenFactory;
        _options = options.Value;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var ok = await _auth.LoginAsync(request.Username, request.Password, ct);
        if (!ok)
        {
            return Unauthorized(new { Message = "用户名或密码错误，或账户已被锁定" });
        }

        var role = _session.Role ?? UserRole.Readonly;
        var userId = _session.UserId!.Value;
        var username = _session.UserName ?? request.Username;
        var displayName = _session.DisplayName;

        var token = _tokenFactory.CreateToken(
            userId, username, displayName ?? username, role, _session.MustChangePassword);

        return Ok(new
        {
            Token = token,
            TokenType = "Bearer",
            ExpiresMinutes = _options.ExpireMinutes,
            User = new
            {
                Id = userId,
                Username = username,
                DisplayName = displayName,
                Role = role.ToString(),
                MustChangePassword = _session.MustChangePassword
            }
        });
    }

    public sealed record LoginRequest(string Username, string Password);
}