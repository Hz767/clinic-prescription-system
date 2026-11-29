using System.Text.RegularExpressions;
using Clinic.QualityGate.Core;

namespace Clinic.QualityGate.Checks;

/// <summary>部署就绪维度：版本一致性、迁移策略、异常兜底、可观测性、容器化与 CI/CD 覆盖。</summary>
public static class DeploymentChecks
{
    public static CheckCategory Run(GateContext ctx)
    {
        var category = new CheckCategory
        {
            Id = "deploy",
            Name = "部署与运维就绪",
            Weight = 10,
            Description = "发布版本一致性、数据库演进策略、全局异常兜底、日志可观测性、容器编排与流水线"
        };

        category.Results.Add(CheckVersionConsistency(ctx));
        category.Results.Add(CheckProductionConfig(ctx));
        category.Results.Add(CheckMigrationStrategy(ctx));
        category.Results.Add(CheckHealthEndpoint(ctx));
        category.Results.Add(CheckGlobalExceptionHandling(ctx));
        category.Results.Add(CheckLogging(ctx));
        category.Results.Add(CheckContainerization(ctx));
        category.Results.Add(CheckOrchestration(ctx));
        category.Results.Add(CheckCiCoverage(ctx));
        category.Results.Add(CheckDeploymentDocs(ctx));
        category.Results.Add(CheckAllowedHosts(ctx));
        category.Results.Add(CheckOpenApiExposure(ctx));
        return category;
    }

    private static CheckResult CheckVersionConsistency(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPL-01",
            Title = "版本号在构建配置、README、CHANGELOG 间一致",
            Severity = Severity.Major,
            Standard = "ISO/IEC 12207 配置管理"
        };

        var props = ctx.ProjectVersion;
        var readmeMatch = Regex.Match(ctx.ReadText("README.md") ?? string.Empty, @"版本[：:]\s*v?(\d+\.\d+\.\d+)");
        var changelogMatch = Regex.Match(ctx.ReadText("CHANGELOG.md") ?? string.Empty, @"##\s*\[(\d+\.\d+\.\d+)\]");

        var readme = readmeMatch.Success ? readmeMatch.Groups[1].Value : "未标注";
        var changelog = changelogMatch.Success ? changelogMatch.Groups[1].Value : "未标注";

        if (props != "unknown" && props == readme && props == changelog)
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"版本号一致：{props}";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"版本号不一致：Directory.Build.props={props}，README={readme}，CHANGELOG={changelog}";
            result.Remediation = "以 Directory.Build.props 为单一版本源，README/CHANGELOG 随发布同步更新；CI 增加一致性校验";
            if (props != readme) result.Evidence.Add(new Evidence { File = "README.md", Snippet = $"标注版本 {readme}" });
            if (props != changelog) result.Evidence.Add(new Evidence { File = "CHANGELOG.md", Snippet = $"最新版本 {changelog}" });
        }
        return result;
    }

    private static CheckResult CheckProductionConfig(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPL-02",
            Title = "生产环境配置与密钥注入机制明确",
            Severity = Severity.Major,
            Standard = "ISO/IEC 12207 部署 / OWASP ASVS 2.6"
        };

        var hasProductionFile = ctx.FileExists("web/backend/src/Clinic.Api/appsettings.Production.json");
        var docs = string.Join("\n",
            ctx.Files("web", ".md").Select(f => f.Text).Concat(
                ctx.Files("docs", ".md").Select(f => f.Text)));
        var documentsEnvOverride = docs.Contains("Jwt__IssuerSigningKey", StringComparison.OrdinalIgnoreCase) ||
                                   docs.Contains("ConnectionStrings__Default", StringComparison.OrdinalIgnoreCase) ||
                                   docs.Contains("环境变量", StringComparison.Ordinal);

        if (hasProductionFile && documentsEnvOverride)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "存在 appsettings.Production.json 且文档说明环境变量覆盖方式";
        }
        else if (documentsEnvOverride)
        {
            result.Status = CheckStatus.Warning;
            result.Message = "文档已说明环境变量注入，但缺少 appsettings.Production.json 基线配置";
            result.Remediation = "补充生产配置基线（不含真实密钥），并在部署清单中列出必填环境变量";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = "未提供生产配置基线，也未说明密钥通过环境变量注入";
            result.Remediation = "新增 appsettings.Production.json（占位符）与部署文档，明确 Jwt__IssuerSigningKey、ConnectionStrings__Default 等必填项";
        }
        return result;
    }

    private static CheckResult CheckMigrationStrategy(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPL-03",
            Title = "数据库结构演进采用可审计迁移",
            Severity = Severity.Major,
            Standard = "ISO/IEC 12207 维护性 / 数据可演进性"
        };

        var hasMigrations = Directory.Exists(Path.Combine(ctx.Root, "src", "Clinic.Infrastructure", "Migrations")) ||
                            Directory.Exists(Path.Combine(ctx.Root, "web", "backend", "src", "Clinic.Infrastructure.Web", "Migrations"));
        var migrateCall = ctx.Scan(
            new Regex(@"\.Migrate(Async)?\s*\(", RegexOptions.Compiled),
            new[] { "src", "web/backend/src" },
            new[] { ".cs" },
            max: 3);
        var ensureCreated = ctx.Scan(
            new Regex(@"EnsureCreated", RegexOptions.Compiled),
            new[] { "src", "web/backend/src" },
            new[] { ".cs" },
            max: 6)
            .Where(e => !e.Snippet.TrimStart().StartsWith("//"))
            .Take(3)
            .ToList();

        if (hasMigrations || migrateCall.Count > 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "存在 EF Core 迁移或显式 Migrate 调用，结构变更可版本化审计";
            result.Evidence.AddRange(migrateCall.Take(2));
        }
        else if (ensureCreated.Count > 0)
        {
            result.Status = CheckStatus.Failed;
            result.Message = "仅使用 EnsureCreated 建库：无法对存量库做增量变更，也无法回滚";
            result.Remediation = "引入 EF Core Migrations，部署时执行 database update；存量库需建立基线迁移并演练升级";
            result.Evidence.AddRange(ensureCreated.Take(2));
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = "未识别数据库初始化策略，需人工确认升级与回滚方案";
        }
        return result;
    }

    private static CheckResult CheckHealthEndpoint(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPL-04",
            Title = "提供服务健康检查端点",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 可操作性"
        };

        var program = ctx.ReadText("web/backend/src/Clinic.Api/Program.cs") ?? string.Empty;
        if (program.Contains("MapHealthChecks", StringComparison.Ordinal) &&
            program.Contains("AddHealthChecks", StringComparison.Ordinal))
        {
            result.Status = CheckStatus.Passed;
            result.Message = "已注册 AddHealthChecks 并暴露 /api/health，可供容器探针与负载均衡使用";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = "未配置健康检查端点，编排平台无法判断实例是否可用";
            result.Remediation = "添加 AddHealthChecks + MapHealthChecks(\"/api/health\")，并纳入数据库连通性检查";
        }
        return result;
    }

    private static CheckResult CheckGlobalExceptionHandling(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPL-05",
            Title = "前后端具备全局异常兜底",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 可靠性"
        };

        var api = ctx.ReadText("web/backend/src/Clinic.Api/Program.cs") ?? string.Empty;
        var apiHandled = api.Contains("UseExceptionHandler", StringComparison.Ordinal) ||
                         api.Contains("IExceptionHandler", StringComparison.Ordinal) ||
                         api.Contains("AddProblemDetails", StringComparison.Ordinal);

        var wpfHandled = ctx.Scan(
            new Regex(@"DispatcherUnhandledException|AppDomain\.CurrentDomain\.UnhandledException|TaskScheduler\.UnobservedTaskException", RegexOptions.Compiled),
            new[] { "src/Clinic.Presentation" },
            new[] { ".cs" },
            max: 3).Count > 0;

        if (apiHandled && wpfHandled)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "Web API 与 WPF 客户端均注册全局异常处理，未捕获异常可记录并友好提示";
        }
        else
        {
            result.Status = wpfHandled || apiHandled ? CheckStatus.Warning : CheckStatus.Failed;
            result.Message = $"全局异常兜底不完整：Web API={(apiHandled ? "有" : "无")}，WPF={(wpfHandled ? "有" : "无")}";
            result.Remediation = "Web 端使用 UseExceptionHandler + ProblemDetails；WPF 注册 DispatcherUnhandledException 与 AppDomain 未处理异常";
        }
        return result;
    }

    private static CheckResult CheckLogging(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPL-06",
            Title = "日志可落盘并可集中采集",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可观测性 / 等保 2.0 安全审计"
        };

        var structured = ctx.Scan(
            new Regex(@"Serilog|NLog|AddFile|RollingFile|FileLogger|WriteTo\.File|AddJsonConsole", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new[] { "src", "web/backend/src" },
            new[] { ".cs" },
            max: 5);

        if (structured.Count > 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "检测到结构化/文件日志配置，可落盘并被采集";
            result.Evidence.Add(structured[0]);
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = "仅使用默认控制台日志，生产故障排查与审计留存不足";
            result.Remediation = "接入 Serilog/NLog 输出 JSON 文件并按天滚动，敏感字段脱敏后集中采集";
        }
        return result;
    }

    private static CheckResult CheckContainerization(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPL-07",
            Title = "Web 前后端可容器化交付",
            Severity = Severity.Major,
            Standard = "ISO/IEC 12207 部署"
        };

        var required = new[]
        {
            "web/backend/Dockerfile", "web/frontend/Dockerfile", "web/docker-compose.yml"
        };
        var missing = required.Where(f => !ctx.FileExists(f)).ToList();

        if (missing.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "后端/前端 Dockerfile 与 compose 编排齐备，可一键构建镜像";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"缺少容器化文件：{string.Join(", ", missing)}";
            result.Remediation = "补齐多阶段 Dockerfile（含非 root 用户、健康检查）与 compose 编排";
            foreach (var file in missing)
                result.Evidence.Add(new Evidence { File = file });
        }
        return result;
    }

    private static CheckResult CheckOrchestration(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPL-08",
            Title = "编排配置具备故障自愈能力",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可靠性"
        };

        var compose = ctx.ReadText("web/docker-compose.yml") ?? string.Empty;
        var hasRestart = compose.Contains("restart:", StringComparison.Ordinal);
        var backendHealth = Regex.IsMatch(compose, @"backend:[\s\S]{0,600}?healthcheck:", RegexOptions.Compiled);

        if (hasRestart && backendHealth)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "compose 配置了 restart 策略与后端健康检查";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"编排缺少：{(hasRestart ? "" : "restart 重启策略；")}{(backendHealth ? "" : "后端 healthcheck；")}";
            result.Remediation = "为各服务设置 restart: unless-stopped，并基于 /api/health 增加健康检查";
            result.Evidence.Add(new Evidence { File = "web/docker-compose.yml" });
        }
        return result;
    }

    private static CheckResult CheckCiCoverage(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPL-09",
            Title = "CI 流水线覆盖双端构建与质量门禁",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 12207 质量保证"
        };

        var ci = ctx.ReadText(".github/workflows/ci.yml") ?? string.Empty;
        if (ci.Length == 0)
        {
            result.Status = CheckStatus.Failed;
            result.Message = "未找到 CI 配置，质量门禁完全依赖人工";
            result.Remediation = "新增 GitHub Actions：Release 构建、双解决方案编译、单元/集成测试、覆盖率与漏洞扫描";
            return result;
        }

        var hasBuild = ci.Contains("dotnet build", StringComparison.Ordinal);
        var hasTests = ci.Contains("dotnet test", StringComparison.Ordinal);
        var hasWeb = ci.Contains("Clinic.Web.sln", StringComparison.Ordinal);
        var hasSecurity = Regex.IsMatch(ci, @"codeql|dependabot|trivy|security", RegexOptions.IgnoreCase);

        if (hasBuild && hasTests && hasWeb && hasSecurity)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "CI 覆盖双端构建、测试与安全扫描";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = "CI 覆盖不完整：" +
                             (hasBuild ? "" : "缺少 Release 构建；") +
                             (hasTests ? "" : "缺少测试；") +
                             (hasWeb ? "" : "未构建 web/backend/Clinic.Web.sln；") +
                             (hasSecurity ? "" : "无依赖/代码安全扫描");
            result.Remediation = "在 CI 中新增 Clinic.Web.sln 构建、覆盖率阈值检查、dotnet list --vulnerable 与 CodeQL";
            result.Evidence.Add(new Evidence { File = ".github/workflows/ci.yml" });
        }
        return result;
    }

    private static CheckResult CheckDeploymentDocs(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPL-10",
            Title = "提供可执行的上线部署与回滚文档",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 12207 部署"
        };

        var docs = ctx.Files("web", ".md").Concat(ctx.Files("docs", ".md")).ToList();
        var deployDoc = docs.FirstOrDefault(f =>
            f.RelativePath.Contains("部署", StringComparison.OrdinalIgnoreCase) ||
            f.RelativePath.Contains("deploy", StringComparison.OrdinalIgnoreCase) ||
            f.Text.Contains("docker compose up", StringComparison.OrdinalIgnoreCase));

        if (deployDoc != null)
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"存在部署说明：{deployDoc.RelativePath}";
            result.Evidence.Add(new Evidence { File = deployDoc.RelativePath });
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = "未找到包含部署步骤的文档，上线依赖个人经验";
            result.Remediation = "补充部署手册：环境变量清单、数据库升级、健康检查、回滚与备份恢复步骤";
        }
        return result;
    }

    private static CheckResult CheckAllowedHosts(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPL-11",
            Title = "生产主机头限制合理",
            Severity = Severity.Minor,
            Standard = "OWASP ASVS 14.4"
        };

        var text = ctx.ReadText("web/backend/src/Clinic.Api/appsettings.json") ?? string.Empty;
        if (Regex.IsMatch(text, @"""AllowedHosts""\s*:\s*""\*"""))
        {
            result.Status = CheckStatus.Warning;
            result.Message = "AllowedHosts 为 *，任意 Host 头均被接受，存在 Host Header 注入风险";
            result.Remediation = "生产配置为实际域名；由网关层做 Host 白名单校验";
            result.Evidence.Add(new Evidence { File = "web/backend/src/Clinic.Api/appsettings.json" });
        }
        else
        {
            result.Status = CheckStatus.Passed;
            result.Message = "AllowedHosts 已限制（或由网关统一控制）";
        }
        return result;
    }

    private static CheckResult CheckOpenApiExposure(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPL-12",
            Title = "接口文档仅在开发环境暴露",
            Severity = Severity.Minor,
            Standard = "OWASP ASVS 14.2"
        };

        var program = ctx.ReadText("web/backend/src/Clinic.Api/Program.cs") ?? string.Empty;
        var guarded = Regex.IsMatch(program, @"IsDevelopment\(\)[\s\S]{0,200}?MapOpenApi", RegexOptions.Compiled);
        if (guarded)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "MapOpenApi 被 IsDevelopment 条件包裹，生产不暴露接口文档";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = "未确认接口文档的暴露条件，生产可能泄露 API 结构";
            result.Remediation = "使用 app.Environment.IsDevelopment() 包裹 MapOpenApi/Swagger";
        }
        return result;
    }
}
