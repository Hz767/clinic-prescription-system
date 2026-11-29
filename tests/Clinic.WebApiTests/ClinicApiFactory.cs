using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Clinic.Shared.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.Tokens;

namespace Clinic.WebApiTests;

/// <summary>
/// Web API 测试宿主：关闭启动期数据库初始化（迁移由部署流水线执行），
/// 注入测试用 JWT 密钥与加密密钥，使端点与鉴权管线可以在无数据库的情况下被验证。
/// </summary>
public sealed class ClinicApiFactory : WebApplicationFactory<Program>
{
    public const string Issuer = "clinic-web";
    public const string Audience = "clinic-web-client";
    public const string SigningKey = "test_only_signing_key_for_webapi_tests_0123456789";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Database:AutoInitialize", "false");
        builder.UseSetting("Jwt:Issuer", Issuer);
        builder.UseSetting("Jwt:Audience", Audience);
        builder.UseSetting("Jwt:IssuerSigningKey", SigningKey);
        // 32 字节全零密钥的 Base64（仅测试用）
        builder.UseSetting("Encryption:Key", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=");
        builder.UseSetting("Encryption:Pepper", "test-only-pepper");
        builder.UseSetting("ConnectionStrings:Default",
            "Host=127.0.0.1;Port=1;Database=clinic_test;Username=clinic;Timeout=1");
    }

    /// <summary>生成与后端配置一致的访问令牌，用于验证受保护端点。</summary>
    public string CreateAccessToken(UserRole role = UserRole.Doctor, long userId = 1, string userName = "admin")
    {
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim(JwtRegisteredClaimNames.UniqueName, userName),
            new Claim(ClaimTypes.Role, role.ToString()),
            new Claim("display_name", "测试医生"),
            new Claim("must_change_password", "false")
        };

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)),
            SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
