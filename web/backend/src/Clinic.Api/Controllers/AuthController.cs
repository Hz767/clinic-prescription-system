using Clinic.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clinic.Api.Controllers;

/// <summary>
/// 登录认证占位入口。Phase 1 将接入 Clinic.Application 的 AuthService 完成真实校验；
/// 当前仅用于打通 JWT 签发链路（仅开发环境生效）。
/// </summary>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly JwtTokenFactory _tokenFactory;
    private readonly IHostEnvironment _env;

    public AuthController(JwtTokenFactory tokenFactory, IHostEnvironment env)
    {
        _tokenFactory = tokenFactory;
        _env = env;
    }

    [HttpPost("token")]
    [AllowAnonymous]
    public IActionResult Login([FromBody] LoginRequest request)
    {
        if (!_env.IsDevelopment())
        {
            return NotFound();
        }

        // ── 占位实现（Phase 1 替换为 AuthService + PermissionChecker）──
        if (request.Username != "admin" || request.Password != "admin123")
        {
            return Unauthorized(new { Message = "用户名或密码错误" });
        }

        var token = _tokenFactory.CreateToken(1, request.Username, new[] { "Doctor" });
        return Ok(new { Token = token, TokenType = "Bearer", ExpiresMinutes = 480 });
    }

    public sealed record LoginRequest(string Username, string Password);
}