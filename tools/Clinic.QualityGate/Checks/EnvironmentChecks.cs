using System.Text.RegularExpressions;
using Clinic.QualityGate.Core;

namespace Clinic.QualityGate.Checks;

/// <summary>环境与配置维度：SDK 锁定、工程元数据、敏感文件忽略规则、工具链可用性。</summary>
public static class EnvironmentChecks
{
    public static CheckCategory Run(GateContext ctx)
    {
        var category = new CheckCategory
        {
            Id = "env",
            Name = "环境与配置",
            Weight = 5,
            Description = "构建环境可复现性、工程元数据完整性、敏感文件忽略规则"
        };

        category.Results.Add(CheckSdk(ctx));
        category.Results.Add(CheckRequiredFiles(ctx));
        category.Results.Add(CheckGitIgnore(ctx));
        category.Results.Add(CheckGitState(ctx));
        category.Results.Add(CheckConfigFiles(ctx));
        category.Results.Add(CheckToolchain(ctx));
        return category;
    }

    private static CheckResult CheckSdk(GateContext ctx)
    {
        var required = ctx.ReadJsonValue("global.json", "sdk", "version");
        var actual = ctx.DotnetVersion;
        var result = new CheckResult
        {
            Id = "ENV-01",
            Title = "SDK 版本锁定与环境一致",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可移植性"
        };

        if (string.IsNullOrWhiteSpace(required))
        {
            result.Status = CheckStatus.Failed;
            result.Message = "未找到 global.json/sdk.version，构建环境不可复现";
            result.Remediation = "提交 global.json 固定 SDK 主次版本，并在 CI 中使用 global-json-file";
            return result;
        }

        if (actual.StartsWith(required, StringComparison.OrdinalIgnoreCase))
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"当前 SDK {actual}，与 global.json 锁定的 {required} 一致";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"当前 SDK {actual} 与锁定版本 {required} 不一致，存在“本机能跑、部署机报错”风险";
            result.Remediation = "安装并切换到 global.json 指定版本（dotnet --list-sdks 检查）";
            result.Evidence.Add(new Evidence { File = "global.json" });
        }
        return result;
    }

    private static CheckResult CheckRequiredFiles(GateContext ctx)
    {
        var required = new[]
        {
            "README.md", "CHANGELOG.md", "LICENSE", "CONTRIBUTING.md", "AGENTS.md",
            "Directory.Build.props", "global.json", ".gitignore", "Clinic.sln"
        };
        var missing = required.Where(f => !ctx.FileExists(f)).ToList();

        var result = new CheckResult
        {
            Id = "ENV-02",
            Title = "工程元数据与文档齐全",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 可维护性"
        };

        if (missing.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"必需文件齐全（{required.Length} 项）";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"缺少 {missing.Count} 个必需文件：{string.Join(", ", missing)}";
            result.Remediation = "补齐开源/交付所需的说明、许可、变更与构建元数据文件";
            foreach (var file in missing)
                result.Evidence.Add(new Evidence { File = file });
        }
        return result;
    }

    private static CheckResult CheckGitIgnore(GateContext ctx)
    {
        var content = ctx.ReadText(".gitignore") ?? string.Empty;
        var rules = new (string Rule, string Label)[]
        {
            ("secrets/", "密钥目录 secrets/"),
            ("*.db", "数据库文件 *.db"),
            ("*.log", "运行日志 *.log"),
            ("Backups/", "备份目录 Backups/"),
            ("appsettings.local.json", "本地配置 appsettings.local.json")
        };

        var missing = rules.Where(r => !content.Contains(r.Rule, StringComparison.OrdinalIgnoreCase)).ToList();
        var result = new CheckResult
        {
            Id = "ENV-03",
            Title = "敏感产物已加入版本忽略规则",
            Severity = Severity.Major,
            Standard = "OWASP ASVS 2.1 / 等保 2.0 数据保护"
        };

        if (missing.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "密钥、数据库、日志、备份目录均在 .gitignore 覆盖范围内";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"缺少以下忽略规则：{string.Join("；", missing.Select(m => m.Label))}";
            result.Remediation = "补充 .gitignore 规则，并执行 git rm --cached 清理已误提交的敏感文件";
            result.Evidence.Add(new Evidence { File = ".gitignore" });
        }
        return result;
    }

    private static CheckResult CheckGitState(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "ENV-04",
            Title = "版本库工作区状态可追溯",
            Severity = Severity.Info,
            Standard = "ISO/IEC 25010 可维护性"
        };

        if (string.IsNullOrWhiteSpace(ctx.Commit))
        {
            result.Status = CheckStatus.Warning;
            result.Message = "无法读取 Git 提交信息（未安装 git 或非 Git 工作区），报告将缺少可追溯版本";
            result.Remediation = "在 Git 仓库内运行检测，确保报告可关联到具体提交";
            return result;
        }

        if (ctx.Dirty)
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"工作区存在未提交改动（{ctx.Branch} @ {ctx.Commit}），检测结果不对应任何可复现提交";
            result.Remediation = "上线前提交或暂存改动，使用干净工作区重新执行门禁";
        }
        else
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"工作区干净（{ctx.Branch} @ {ctx.Commit}）";
        }
        return result;
    }

    private static CheckResult CheckConfigFiles(GateContext ctx)
    {
        var required = new[]
        {
            "src/Clinic.Presentation/appsettings.json",
            "web/backend/src/Clinic.Api/appsettings.json",
            "web/frontend/package.json",
            "web/docker-compose.yml"
        };
        var missing = required.Where(f => !ctx.FileExists(f)).ToList();

        var result = new CheckResult
        {
            Id = "ENV-05",
            Title = "运行配置与部署编排文件存在",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 可操作性"
        };

        if (missing.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "WPF / Web API / 前端 / 容器编排配置均存在";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"缺少配置或编排文件：{string.Join(", ", missing)}";
            result.Remediation = "补齐运行配置与容器编排文件，确保可重复部署";
            foreach (var file in missing)
                result.Evidence.Add(new Evidence { File = file });
        }
        return result;
    }

    private static CheckResult CheckToolchain(GateContext ctx)
    {
        var node = ctx.Runner.Run("node", new[] { "--version" }, ctx.Root, 30);
        var npm = ctx.RunShell("npm --version", ctx.Root, 30);
        ctx.NodeVersion = node.Ok ? node.StdOut.Trim() : "unknown";
        ctx.NpmVersion = npm.Ok ? npm.StdOut.Trim() : "unknown";

        var result = new CheckResult
        {
            Id = "ENV-06",
            Title = "前后端构建工具链可用",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可移植性"
        };

        if (node.Ok && npm.Ok)
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"Node {ctx.NodeVersion} / npm {ctx.NpmVersion} 可用";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"Node/npm 不可用（Node={ctx.NodeVersion}, npm={ctx.NpmVersion}），前端构建检查将失败或跳过";
            result.Remediation = "安装 Node.js LTS 与 npm，或使用仓库约定的容器化构建环境";
        }
        return result;
    }
}
