using System.Globalization;
using System.Text.Json;
using Clinic.QualityGate.Core;

namespace Clinic.QualityGate.Checks;

/// <summary>依赖与供应链维度：已知漏洞、依赖锁定与可复现还原。</summary>
public static class DependencyChecks
{
    public static CheckCategory Run(GateContext ctx)
    {
        var category = new CheckCategory
        {
            Id = "dep",
            Name = "依赖与供应链",
            Weight = 8,
            Description = "NuGet/npm 已知漏洞、依赖锁定与构建可复现性"
        };

        category.Results.Add(CheckNuGetVulnerabilities(ctx));
        category.Results.Add(CheckNpmAudit(ctx));
        category.Results.Add(CheckLockFiles(ctx));
        return category;
    }

    private static CheckResult CheckNuGetVulnerabilities(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPD-01",
            Title = "NuGet 依赖无已知高危漏洞",
            Severity = Severity.Major,
            Standard = "OWASP A06 易受攻击组件 / 供应链安全"
        };

        if (ctx.Options.SkipDeps)
        {
            result.Status = CheckStatus.Skipped;
            result.Message = "已通过 --skip-deps 跳过";
            return result;
        }

        var run = ctx.Runner.Run(
            "dotnet",
            new[]
            {
                // 注意：dotnet list package 不接受 --nologo，加上会导致命令失败且无 JSON 输出
                "list", "Clinic.sln", "package", "--vulnerable",
                "--include-transitive", "--format", "json"
            },
            ctx.Root,
            240,
            ctx.LogLine);

        var json = ExtractJson(run.StdOut);
        if (json == null)
        {
            result.Status = CheckStatus.Warning;
            result.Severity = Severity.Info;
            result.Message = "无法获取 NuGet 漏洞数据（可能处于离线环境或被私有源限制），需在联网 CI 中补充扫描";
            result.Remediation = "在 CI 中执行 dotnet list package --vulnerable，或接入 Dependabot/Trivy";
            return result;
        }

        var findings = new List<(string Package, string Severity, string? Url)>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var project in doc.RootElement.GetProperty("projects").EnumerateArray())
            {
                // 无包引用的项目不会输出 frameworks 节点
                if (!project.TryGetProperty("frameworks", out var frameworks)) continue;
                foreach (var framework in frameworks.EnumerateArray())
                {
                    foreach (var key in new[] { "topLevelPackages", "transitivePackages" })
                    {
                        if (!framework.TryGetProperty(key, out var packages)) continue;
                        foreach (var package in packages.EnumerateArray())
                        {
                            if (!package.TryGetProperty("vulnerabilities", out var vulns)) continue;
                            var id = package.TryGetProperty("id", out var idElement) ? idElement.GetString() : "unknown";
                            var version = package.TryGetProperty("resolvedVersion", out var versionElement)
                                ? versionElement.GetString()
                                : "?";
                            foreach (var vuln in vulns.EnumerateArray())
                            {
                                var severity = vuln.TryGetProperty("severity", out var sev) ? sev.GetString() ?? "" : "";
                                var url = vuln.TryGetProperty("advisoryUrl", out var urlElement) ? urlElement.GetString() : null;
                                findings.Add(($"{id} {version}", severity, url));
                            }
                        }
                    }
                }
            }
        }
        catch (Exception)
        {
            result.Status = CheckStatus.Warning;
            result.Severity = Severity.Info;
            result.Message = "NuGet 漏洞输出无法解析，跳过自动判定";
            return result;
        }

        var severe = findings.Where(f =>
            f.Severity.Contains("high", StringComparison.OrdinalIgnoreCase) ||
            f.Severity.Contains("critical", StringComparison.OrdinalIgnoreCase)).ToList();

        if (findings.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "未发现已知 NuGet 漏洞（含传递依赖）";
        }
        else if (severe.Count > 0)
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"发现 {severe.Count} 个高危/严重漏洞依赖";
            result.Remediation = "升级受影响包到修复版本；无法升级时评估替换或隔离调用";
            foreach (var item in severe.Take(10))
                result.Evidence.Add(new Evidence { File = $"{item.Package} — {item.Severity} — {item.Url}" });
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"发现 {findings.Count} 个低/中危依赖漏洞，建议排期升级";
            foreach (var item in findings.Take(10))
                result.Evidence.Add(new Evidence { File = $"{item.Package} — {item.Severity} — {item.Url}" });
        }
        return result;
    }

    private static CheckResult CheckNpmAudit(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPD-02",
            Title = "前端依赖无已知高危漏洞",
            Severity = Severity.Major,
            Standard = "OWASP A06 / 供应链安全"
        };

        if (ctx.Options.SkipDeps || ctx.Options.SkipFrontend)
        {
            result.Status = CheckStatus.Skipped;
            result.Message = "已跳过前端依赖审计";
            return result;
        }

        if (!Directory.Exists(Path.Combine(ctx.FrontendDir, "node_modules")))
        {
            result.Status = CheckStatus.Skipped;
            result.Message = "node_modules 不存在，跳过 npm audit";
            return result;
        }

        var run = ctx.RunShell("npm audit --json", ctx.FrontendDir, 180, ctx.LogLine);
        var json = ExtractJson(run.Output);
        if (json == null)
        {
            result.Status = CheckStatus.Warning;
            result.Severity = Severity.Info;
            result.Message = "npm audit 无法完成（离线或私有源），需在联网 CI 中补充";
            result.Remediation = "在 CI 中执行 npm audit --audit-level=high，或接入 Dependabot";
            return result;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("metadata", out var metadata) ||
                !metadata.TryGetProperty("vulnerabilities", out var vulns))
            {
                result.Status = CheckStatus.Passed;
                result.Message = "npm audit 未报告漏洞";
                return result;
            }

            int Get(string name) => vulns.TryGetProperty(name, out var value) ? value.GetInt32() : 0;

            var critical = Get("critical");
            var high = Get("high");
            var moderate = Get("moderate");
            var low = Get("low");
            var total = critical + high + moderate + low;

            result.Metric = total;
            result.Unit = "个";
            if (critical + high > 0)
            {
                result.Status = CheckStatus.Failed;
                result.Message = $"前端依赖存在 {critical} 严重 / {high} 高危漏洞（中危 {moderate}，低危 {low}）";
                result.Remediation = "执行 npm audit fix，必要时升级主版本；构建镜像中移除 devDependencies";
            }
            else if (moderate > 0)
            {
                result.Status = CheckStatus.Warning;
                result.Message = $"前端依赖存在 {moderate} 个中危漏洞（低危 {low}）";
                result.Remediation = "排期升级受影响依赖，并复核间接依赖来源";
            }
            else
            {
                result.Status = CheckStatus.Passed;
                result.Message = total == 0 ? "npm audit 未发现漏洞" : $"仅存在 {low} 个低危漏洞";
            }
        }
        catch (Exception)
        {
            result.Status = CheckStatus.Warning;
            result.Severity = Severity.Info;
            result.Message = "npm audit 输出无法解析，跳过自动判定";
        }
        return result;
    }

    private static CheckResult CheckLockFiles(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "DPD-03",
            Title = "依赖版本锁定，构建可复现",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可移植性 / 供应链完整性"
        };

        var hasNpmLock = ctx.FileExists("web/frontend/package-lock.json");
        var nugetLocks = ctx.Files(".", ".lock.json").Select(f => f.RelativePath).ToList();

        if (hasNpmLock && nugetLocks.Count > 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"npm 与 NuGet 均启用锁文件（NuGet {nugetLocks.Count} 个）";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = "依赖锁定不完整：" +
                             (hasNpmLock ? "" : "缺少 package-lock.json；") +
                             (nugetLocks.Count > 0 ? "" : "未启用 packages.lock.json；");
            result.Remediation = "CI 使用 npm ci；在 Directory.Build.props 开启 RestorePackagesWithLockFile 并提交锁文件";
        }
        return result;
    }

    private static string? ExtractJson(string output)
    {
        var start = output.IndexOf('{');
        var end = output.LastIndexOf('}');
        return start >= 0 && end > start ? output[start..(end + 1)] : null;
    }
}
