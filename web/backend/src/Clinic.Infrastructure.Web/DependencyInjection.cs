using System.Security.Cryptography;
using System.Text;
using Clinic.Application.Interfaces;
using Clinic.Domain.Interfaces;
using Clinic.Infrastructure.Common;
using Clinic.Infrastructure.Data;
using Clinic.Infrastructure.Encryption;
using Clinic.Infrastructure.Pdf;
using Clinic.Infrastructure.Repositories;
using Clinic.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Clinic.Infrastructure.Web;

/// <summary>
/// Web 版基础设施层 DI 注册。
/// 复用内核领域/应用层，改用 PostgreSQL + Npgsql，去除全部 WPF/SQLite 依赖。
/// </summary>
public static class DependencyInjection
{
    private const int AesKeySize = 32; // AES-256

    public static IServiceCollection AddInfrastructureWeb(
        this IServiceCollection services,
        IConfiguration config)
    {
        var connectionString = config.GetConnectionString("Default")
            ?? throw new InvalidOperationException("缺少数据库连接字符串：ConnectionStrings:Default");

        var secretsDir = config["Encryption:SecretsDir"];

        // 解析 AES-256 加密密钥与密码哈希 Pepper（优先级：环境变量 > 配置 > 密钥文件）
        var encryptionKey = ResolveEncryptionKey(
            config["Encryption:Key"], secretsDir);
        var pepper = ResolvePepper(
            config["Encryption:Pepper"], secretsDir);

        // PostgreSQL DbContext（Scoped）
        services.AddDbContext<ClinicDbContext>(options =>
            options.UseNpgsql(connectionString));

        // 泛型仓储 + 工作单元（Scoped）
        services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        // 安全服务（Singleton：无状态）
        services.AddSingleton<IEncryptionService>(
            _ => new AesGcmEncryptionService(encryptionKey));
        services.AddSingleton<IPasswordHasher>(sp =>
            new Pbkdf2PasswordHasher(
                pepper,
                sp.GetService<ILogger<Pbkdf2PasswordHasher>>()));

        // 系统时钟 + PDF 生成（Singleton：无状态）
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IPdfService, QuestPdfService>();

        return services;
    }

    /// <summary>
    /// 解析 AES-256 加密密钥。
    /// 优先级：环境变量 CLINIC_ENCRYPTION_KEY &gt; 配置 Base64(32字节) &gt; 配置字符串(SHA256 派生) &gt; 密钥文件。
    /// 与内核 AddInfrastructure 保持一致的解析规则，确保已迁移数据可解密。
    /// </summary>
    private static byte[] ResolveEncryptionKey(string? configuredKey, string? secretsDir)
    {
        var envKey = Environment.GetEnvironmentVariable("CLINIC_ENCRYPTION_KEY");
        if (!string.IsNullOrWhiteSpace(envKey))
            configuredKey = envKey;

        if (!string.IsNullOrWhiteSpace(configuredKey))
        {
            try
            {
                var key = Convert.FromBase64String(configuredKey);
                if (key.Length == AesKeySize)
                    return key;
            }
            catch
            {
                // 非 Base64 格式，走 SHA256 派生
            }
            return SHA256.HashData(Encoding.UTF8.GetBytes(configuredKey));
        }

        foreach (var dir in SecretCandidateDirs(secretsDir))
        {
            var keyPath = Path.Combine(dir, "encryption.key");
            if (File.Exists(keyPath))
            {
                var existing = ReadKeyFile(keyPath);
                if (existing is not null)
                    return existing;
            }
        }

        // 开发短路：未配置密钥时禁用（生产必须通过环境变量/配置注入，否则加密数据不可解密）
        throw new InvalidOperationException(
            "未配置 AES-256 加密密钥。请通过环境变量 CLINIC_ENCRYPTION_KEY 或配置 Encryption:Key 提供 32 字节 Base64 密钥。");
    }

    /// <summary>解析密码哈希 Pepper。优先级：环境变量 &gt; 配置字符串 &gt; pepper.key 文件。</summary>
    private static string ResolvePepper(string? configuredPepper, string? secretsDir)
    {
        var envPepper = Environment.GetEnvironmentVariable("CLINIC_ENCRYPTION_PEPPER");
        if (!string.IsNullOrWhiteSpace(envPepper))
            return envPepper;
        if (!string.IsNullOrWhiteSpace(configuredPepper))
            return configuredPepper;

        foreach (var dir in SecretCandidateDirs(secretsDir))
        {
            var path = Path.Combine(dir, "pepper.key");
            if (File.Exists(path))
            {
                var value = File.ReadAllText(path).Trim();
                if (value.Length > 0)
                    return value;
            }
        }

        throw new InvalidOperationException(
            "未配置密码哈希 Pepper。请通过环境变量 CLINIC_ENCRYPTION_PEPPER 或配置 Encryption:Pepper 提供。");
    }

    private static IReadOnlyList<string> SecretCandidateDirs(string? secretsDir)
    {
        var dirs = new List<string>();
        if (!string.IsNullOrWhiteSpace(secretsDir))
            dirs.Add(secretsDir);
        if (!dirs.Contains(AppContext.BaseDirectory))
            dirs.Add(AppContext.BaseDirectory);
        return dirs;
    }

    private static byte[]? ReadKeyFile(string keyPath)
    {
        try
        {
            var raw = File.ReadAllBytes(keyPath);
            if (raw.Length == AesKeySize)
                return raw;

            var text = Encoding.UTF8.GetString(raw).Trim();
            if (string.IsNullOrWhiteSpace(text))
                return null;
            var decoded = Convert.FromBase64String(text);
            if (decoded.Length == AesKeySize)
                return decoded;
        }
        catch
        {
            // 文件被占用或格式非法时忽略
        }
        return null;
    }
}