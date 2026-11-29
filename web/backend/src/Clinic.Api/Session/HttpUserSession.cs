using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Clinic.Application.Interfaces;
using Clinic.Shared.Enums;

namespace Clinic.Api.Session;

/// <summary>
/// 基于 JWT Claims 的用户会话（Web 版）。
/// 覆盖 Application 层的 Singleton 内存会话，实现每个 HTTP 请求独立的会话状态：
/// 认证信息从请求的 ClaimsPrincipal（由 JwtBearer 从 Access Token 解析）读取，
/// 登录请求内部使用内存字段暂存（供 AuthService 审计等写入后本请求后续读取）。
/// </summary>
public sealed class HttpUserSession : IUserSession
{
    private readonly IHttpContextAccessor _http;

    // 登录请求内经 IUserSession.SetAuthenticated 暂存的内存状态
    private long? _memUserId;
    private string? _memUserName;
    private string? _memDisplayName;
    private UserRole? _memRole;
    private bool _memMustChangePassword;

    public HttpUserSession(IHttpContextAccessor http) => _http = http;

    private ClaimsPrincipal? Claims =>
        _http.HttpContext?.User is { Identity: { IsAuthenticated: true } } user ? user : null;

    public bool IsAuthenticated =>
        Claims is not null || _memUserId.HasValue;

    public long? UserId
    {
        get
        {
            var sub = Claims?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
            if (long.TryParse(sub, out var id))
                return id;
            return _memUserId;
        }
    }

    public string? UserName
    {
        get
        {
            var name = Claims?.FindFirst(JwtRegisteredClaimNames.UniqueName)?.Value;
            return string.IsNullOrWhiteSpace(name) ? _memUserName : name;
        }
    }

    public string? DisplayName
    {
        get
        {
            var name = Claims?.FindFirst(DisplayNameClaim)?.Value;
            return string.IsNullOrWhiteSpace(name) ? _memDisplayName : name;
        }
    }

    public UserRole? Role
    {
        get
        {
            var role = Claims?.FindFirst(ClaimTypes.Role)?.Value;
            if (Enum.TryParse<UserRole>(role, out var parsed))
                return parsed;
            return _memRole;
        }
    }

    public bool MustChangePassword
    {
        get
        {
            var flag = Claims?.FindFirst(MustChangePasswordClaim)?.Value;
            return bool.TryParse(flag, out var value) ? value : _memMustChangePassword;
        }
    }

    public void SetAuthenticated(long userId, string username, string displayName, UserRole role, bool mustChangePassword = false)
    {
        _memUserId = userId;
        _memUserName = username;
        _memDisplayName = displayName;
        _memRole = role;
        _memMustChangePassword = mustChangePassword;
    }

    public void UpdateDisplayName(string newDisplayName) => _memDisplayName = newDisplayName;

    public void Clear()
    {
        _memUserId = null;
        _memUserName = null;
        _memDisplayName = null;
        _memRole = null;
        _memMustChangePassword = false;
    }

    // 与 JwtTokenFactory 保持一致的自定义 claim 名
    public const string DisplayNameClaim = "display_name";
    public const string MustChangePasswordClaim = "must_change_password";
}