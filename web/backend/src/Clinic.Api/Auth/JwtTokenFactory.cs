using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Clinic.Shared.Enums;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Clinic.Api.Auth;

/// <summary>
/// 生成 JWT 访问令牌。签名密钥取自配置（生产环境须经环境变量覆盖，严禁提交真实密钥）。
/// 令牌内置 sub / unique_name / display_name / must_change_password / role 等 Claims，
/// 供 HttpUserSession 在无数据库查询的情况下恢复当前用户上下文。
/// </summary>
public sealed class JwtTokenFactory
{
    private readonly JwtOptions _options;
    private readonly SymmetricSecurityKey _key;

    public const string DisplayNameClaim = "display_name";
    public const string MustChangePasswordClaim = "must_change_password";

    public JwtTokenFactory(IOptions<JwtOptions> options)
    {
        _options = options.Value;
        _key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.IssuerSigningKey));
    }

    public string CreateToken(long userId, string username, string displayName, UserRole role, bool mustChangePassword)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.UniqueName, username),
            new(DisplayNameClaim, string.IsNullOrWhiteSpace(displayName) ? username : displayName),
            new(MustChangePasswordClaim, mustChangePassword ? "true" : "false"),
            new(ClaimTypes.Role, role.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
        };

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: DateTime.UtcNow.AddMinutes(_options.ExpireMinutes),
            signingCredentials: new SigningCredentials(_key, SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}