using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Clinic.Api.Auth;
using Clinic.Api.Ai;
using Clinic.Api.Session;
using Clinic.Api.Services;
using Clinic.Infrastructure.Data;
using Clinic.Infrastructure.Web;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Clinic.Application;
using Clinic.Application.Interfaces;
using Clinic.Domain.Interfaces;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

var jwtSection = builder.Configuration.GetSection(JwtOptions.SectionName);
builder.Services.Configure<JwtOptions>(jwtSection);

// 生产环境必须通过环境变量 Jwt__IssuerSigningKey 覆盖开发占位密钥
var signingKey = jwtSection[nameof(JwtOptions.IssuerSigningKey)] ?? string.Empty;

// 密钥缺失时立即失败，避免以空密钥启动后所有令牌均可被伪造
if (string.IsNullOrWhiteSpace(signingKey) || Encoding.UTF8.GetByteCount(signingKey) < 32)
{
    throw new InvalidOperationException(
        "未配置有效的 JWT 签名密钥。请设置环境变量 Jwt__IssuerSigningKey（或配置 Jwt:IssuerSigningKey），" +
        "长度不少于 32 字节；本地开发请使用 appsettings.Development.json。");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtSection[nameof(JwtOptions.Issuer)],
            ValidAudience = jwtSection[nameof(JwtOptions.Audience)],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            NameClaimType = JwtRegisteredClaimNames.UniqueName,
            RoleClaimType = ClaimTypes.Role,
        };
    });
builder.Services.AddAuthorization();

// ── 内核复用：应用服务 + FluentValidation 验证器 ──
builder.Services.AddApplication();

// ── Web 版基础设施：PostgreSQL + 加密/哈希/泛型仓储 + PDF ──
builder.Services.AddInfrastructureWeb(builder.Configuration);

// ── 用户会话：从 JWT Claims 恢复，覆盖 Application 的 Singleton 内存会话，
//    使每个 HTTP 请求拥有各自独立的会话状态（多用户并发安全）──
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IUserSession>(sp =>
    new HttpUserSession(sp.GetRequiredService<IHttpContextAccessor>()));

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

// ── 限流：登录/鉴权接口与 AI 调用单独配额，避免暴力破解与模型滥用 ──
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 300,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst
            }));

    // 登录等匿名接口：按来源 IP 更严格限制，缓解口令爆破
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        }));

    // AI 接口：按登录用户限制，避免单用户耗尽推理资源
    options.AddPolicy("ai", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.Identity?.Name ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        }));
});

builder.Services.AddSingleton<JwtTokenFactory>();
builder.Services.AddScoped<DoctorPreferenceStore>();

// ── 全局异常兜底：业务异常映射为 4xx + { message }，未预期异常 500 并记录日志 ──
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<Clinic.Api.Middleware.ApiExceptionHandler>();

// ── DeepSeek AI Harness：统一模型网关（在线/离线切换）+ 护栏 + 留痕 ──
{
    // API Key 优先从环境变量 DeepSeek__ApiKey，其次从 secrets/deepseek.key 文件读取
    builder.Services.AddSingleton<IModelGateway>(sp =>
    {
        var envKey = Environment.GetEnvironmentVariable("DeepSeek__ApiKey");
        var fileKey = TryReadSecretFile(builder.Environment.ContentRootPath, "deepseek.key");
        var config = sp.GetRequiredService<IConfiguration>();
        var key = !string.IsNullOrWhiteSpace(envKey) ? envKey
                : !string.IsNullOrWhiteSpace(fileKey) ? fileKey
                : null;

        var endpoint = config["DeepSeek:Endpoint"] ?? string.Empty;
        var model = config["DeepSeek:Model"] ?? "deepseek-chat";

        // 优先级：① 在线 DeepSeek（配了 Key）→ ② 本地 llama.cpp 模型（如 Bonsai，LocalLlm:Enabled）
        //          → ③ Mock（离线占位）。后端对接即可，UiController 无需感知网关换用。
        if (!string.IsNullOrWhiteSpace(key))
            return new DeepSeekGateway(key, endpoint, model);

        if (bool.TryParse(config["LocalLlm:Enabled"], out var localEnabled) && localEnabled)
        {
            var baseUrl = config["LocalLlm:BaseUrl"] ?? "http://127.0.0.1:8080";
            var localModel = config["LocalLlm:Model"] ?? "bonsai";
            return new LlamaServerGateway(baseUrl, localModel);
        }

        return new MockGateway();
    });
    builder.Services.AddSingleton<IPolicyGate, DefaultPolicyGate>();
    builder.Services.AddScoped<IReplayStore, PostgresReplayStore>();
    builder.Services.AddScoped<AiHarness>();
}

var app = builder.Build();

// 全局异常兜底：业务异常 → 4xx + { message }，未预期异常 → 500 并记日志
app.UseExceptionHandler();

// ── 数据库初始化（EF Core 迁移）+ 种子数据（幂等）──
// Database:AutoInitialize=false 时跳过启动期建库/迁移，改由部署流水线执行
// `dotnet ef database update`（生产推荐），也便于集成测试在不连库的情况下启动宿主。
if (app.Configuration.GetValue("Database:AutoInitialize", true))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<ClinicDbContext>();
    await DatabaseInitializer.InitializeAsync(db);

    // doctor_preferences 表不在 EF 模型中（自由格式首选项），此处按幂等 SQL 建表
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
            await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS doctor_preferences (
                id BIGSERIAL PRIMARY KEY,
                user_id BIGINT NOT NULL UNIQUE,
                preferences_json TEXT NOT NULL DEFAULT '{}',
                updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
            );
            """;
        await cmd.ExecuteNonQueryAsync();
    }

    // 初始口令：优先取配置 Seed:InitialPassword（环境变量 Seed__InitialPassword）；
    // 未配置时生成一次性随机口令并写入 secrets/initial-password.txt，杜绝出厂弱口令。
    var configuredSeedPassword = app.Configuration["Seed:InitialPassword"];
    var seededPassword = await DbSeeder.SeedAsync(
        db,
        scope.ServiceProvider.GetRequiredService<IPasswordHasher>(),
        scope.ServiceProvider.GetRequiredService<IEncryptionService>(),
        configuredSeedPassword);

    if (!string.IsNullOrWhiteSpace(seededPassword) && string.IsNullOrWhiteSpace(configuredSeedPassword))
    {
        var secretsDir = Path.Combine(app.Environment.ContentRootPath, "secrets");
        Directory.CreateDirectory(secretsDir);
        var passwordFile = Path.Combine(secretsDir, "initial-password.txt");
        await File.WriteAllTextAsync(passwordFile, seededPassword);
        app.Logger.LogWarning(
            "首次建库已生成随机初始口令（内置账号 admin/nurse/reader/pharmacist），首次登录后必须修改；口令文件：{Path}",
            passwordFile);
    }

    // 为 Doctor 角色用户幂等补建医生档案（种子只建 SysUser，不建 DoctorProfile；
    // Web 端暂缺注册入口，故在此为已存在的医生账号自动建档）
    await SeedDoctorProfilesAsync(db);

    // AI 调用留痕表（存量库不自动迁移，此处幂等建表）
    await Clinic.Api.Ai.PostgresReplayStore.EnsureTableAsync(db);
}

/// <summary>从 secrets 目录读取密钥文件（gitignored，运行时不打印内容）。</summary>
static string? TryReadSecretFile(string contentRoot, string fileName)
{
    var path = Path.Combine(contentRoot, "secrets", fileName);
    if (File.Exists(path))
    {
        var value = File.ReadAllText(path).Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
    return null;
}

/// <summary>为所有 Doctor 角色用户幂等创建默认医生档案（已存在则跳过）。</summary>
static async Task SeedDoctorProfilesAsync(ClinicDbContext db)
{
    var doctors = await db.SysUsers
        .Where(u => u.Role == Clinic.Shared.Enums.UserRole.Doctor)
        .ToListAsync();
    if (doctors.Count == 0)
        return;

    foreach (var doctor in doctors)
    {
        var exists = await db.DoctorProfiles.AnyAsync(p => p.UserId == doctor.Id);
        if (exists)
            continue;

        db.DoctorProfiles.Add(new Clinic.Domain.Entities.DoctorProfile
        {
            UserId = doctor.Id,
            FullName = doctor.DisplayName,
            Status = 1, // 1=已通过（内置账号默认已审核）
            UpdatedAt = DateTime.UtcNow
        });
    }

    await db.SaveChangesAsync();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
// 健康检查独立到 /api/health/live，避免与 HealthController 的 GET /api/health 同路径冲突
app.MapHealthChecks("/api/health/live");

app.Run();

/// <summary>对外可见的入口类型，供 WebApplicationFactory&lt;Program&gt; 集成测试使用。</summary>
public partial class Program;