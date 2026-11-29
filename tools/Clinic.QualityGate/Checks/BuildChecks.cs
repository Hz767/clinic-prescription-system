using System.Diagnostics;
using System.Text.RegularExpressions;
using Clinic.QualityGate.Core;

namespace Clinic.QualityGate.Checks;

/// <summary>构建维度：主解决方案、Web 解决方案、前端产物、服务端发布产物。</summary>
public static class BuildChecks
{
    private static readonly Regex ErrorLine = new(@":\s*error\s+[A-Z]+\d+", RegexOptions.Compiled);
    private static readonly Regex WarningCount = new(@"(\d+)\s+Warning\(s\)", RegexOptions.Compiled);
    private static readonly Regex WarningLine = new(@":\s*warning\s+[A-Z]+\d+", RegexOptions.Compiled);
    private static readonly Regex TsError = new(@"error\s+TS\d+", RegexOptions.Compiled);

    public static CheckCategory Run(GateContext ctx)
    {
        var category = new CheckCategory
        {
            Id = "build",
            Name = "构建与编译",
            Weight = 15,
            Description = "桌面端与 Web 端可重复构建、前端产物可生成、服务端可发布"
        };

        category.Results.Add(BuildMainSolution(ctx));
        category.Results.Add(BuildWebSolution(ctx));
        category.Results.Add(BuildFrontend(ctx));
        category.Results.Add(PublishApi(ctx));
        category.Results.Add(CheckWarnings(ctx));
        return category;
    }

    private static CheckResult BuildMainSolution(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "BLD-01",
            Title = "主解决方案 Release 构建通过",
            Severity = Severity.Blocker,
            Standard = "ISO/IEC 25010 功能性/可维护性"
        };

        if (ctx.Options.SkipBuild)
        {
            result.Status = CheckStatus.Skipped;
            result.Message = "已通过 --skip-build 跳过";
            return result;
        }

        var running = Process.GetProcessesByName("Clinic.Presentation").Length > 0;
        var stopwatch = Stopwatch.StartNew();
        var run = ctx.Runner.Run(
            "dotnet",
            new[] { "build", "Clinic.sln", "-c", "Release", "--nologo", "-v", "m" },
            ctx.Root,
            900,
            ctx.LogLine);
        stopwatch.Stop();
        result.Duration = stopwatch.Elapsed;

        ctx.MainBuildPassed = run.Ok;
        if (run.Ok)
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"Clinic.sln（{ctx.MainSolution}）构建成功，用时 {stopwatch.Elapsed.TotalSeconds:F1}s";
            if (running)
                result.Message += "；注意：检测时 Clinic.Presentation 正在运行，请确认未使用旧二进制";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = run.TimedOut
                ? "构建超时（>15 分钟），可能存在还原阻塞或死循环"
                : $"构建失败（退出码 {run.ExitCode}）";
            result.Remediation = running
                ? "先停止正在运行的 Clinic.Presentation 进程，再重新构建：Get-Process Clinic.Presentation | Stop-Process -Force"
                : "修复编译错误后重新执行门禁；CI 必须保证 Release 构建为绿";
            foreach (var line in ExtractErrorLines(run.Output, 6))
                result.Evidence.Add(new Evidence { File = line });
        }
        return result;
    }

    private static CheckResult BuildWebSolution(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "BLD-02",
            Title = "Web 后端解决方案 Release 构建通过",
            Severity = Severity.Blocker,
            Standard = "ISO/IEC 25010 功能性"
        };

        if (ctx.Options.SkipBuild)
        {
            result.Status = CheckStatus.Skipped;
            result.Message = "已通过 --skip-build 跳过";
            return result;
        }

        var stopwatch = Stopwatch.StartNew();
        var run = ctx.Runner.Run(
            "dotnet",
            new[] { "build", "web/backend/Clinic.Web.sln", "-c", "Release", "--nologo", "-v", "m" },
            ctx.Root,
            900,
            ctx.LogLine);
        stopwatch.Stop();
        result.Duration = stopwatch.Elapsed;

        if (run.Ok)
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"Clinic.Web.sln 构建成功，用时 {stopwatch.Elapsed.TotalSeconds:F1}s";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = run.TimedOut
                ? "构建超时（>15 分钟）"
                : $"构建失败（退出码 {run.ExitCode}），Web 端无法交付";
            result.Remediation = "确保内核层改动同时通过 Clinic.sln 与 web/backend/Clinic.Web.sln 编译";
            foreach (var line in ExtractErrorLines(run.Output, 6))
                result.Evidence.Add(new Evidence { File = line });
        }
        return result;
    }

    private static CheckResult BuildFrontend(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "BLD-03",
            Title = "前端 TypeScript + Vite 生产构建通过",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 功能性"
        };

        if (ctx.Options.SkipFrontend)
        {
            result.Status = CheckStatus.Skipped;
            result.Message = "已通过 --skip-frontend 跳过";
            return result;
        }

        if (!Directory.Exists(Path.Combine(ctx.FrontendDir, "node_modules")))
        {
            result.Status = CheckStatus.Failed;
            result.Message = "web/frontend/node_modules 不存在，无法执行生产构建";
            result.Remediation = "执行 npm ci（或 npm install）后再运行门禁；CI 中应使用 npm ci 保证锁文件一致";
            return result;
        }

        var stopwatch = Stopwatch.StartNew();
        var run = ctx.RunShell("npm run build", ctx.FrontendDir, 600, ctx.LogLine);
        stopwatch.Stop();
        result.Duration = stopwatch.Elapsed;

        var distIndex = Path.Combine(ctx.FrontendDir, "dist", "index.html");
        if (run.Ok && File.Exists(distIndex))
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"web/frontend 构建成功并生成 dist/index.html，用时 {stopwatch.Elapsed.TotalSeconds:F1}s";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = run.TimedOut
                ? "前端构建超时（>10 分钟）"
                : "前端构建失败，dist 产物不可用";
            result.Remediation = "修复 TypeScript 类型错误或 Vite 构建错误；构建必须在 CI 中作为发布前置条件";
            var errors = run.Output.Split('\n')
                .Where(l => TsError.IsMatch(l) || l.Contains("error", StringComparison.OrdinalIgnoreCase))
                .Take(6);
            foreach (var line in errors)
                result.Evidence.Add(new Evidence { File = line.Trim() });
        }
        return result;
    }

    private static CheckResult PublishApi(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "BLD-04",
            Title = "Web API 可生成发布产物",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 可移植性"
        };

        if (ctx.Options.SkipBuild || ctx.Options.SkipPublish)
        {
            result.Status = CheckStatus.Skipped;
            result.Message = "已跳过发布验证（--skip-build 或 --skip-publish）";
            return result;
        }

        var output = Path.Combine(ctx.ArtifactsDir, "publish", "api");
        if (Directory.Exists(output)) Directory.Delete(output, recursive: true);

        var stopwatch = Stopwatch.StartNew();
        var run = ctx.Runner.Run(
            "dotnet",
            new[]
            {
                "publish", "web/backend/src/Clinic.Api/Clinic.Api.csproj",
                "-c", "Release", "-o", output, "--nologo", "-v", "m"
            },
            ctx.Root,
            900,
            ctx.LogLine);
        stopwatch.Stop();
        result.Duration = stopwatch.Elapsed;

        var dll = Path.Combine(output, "Clinic.Api.dll");
        if (run.Ok && File.Exists(dll))
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"发布成功，产物目录 {ctx.Relative(output)}（含 Clinic.Api.dll）";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = run.TimedOut ? "发布超时" : "dotnet publish 失败，服务端无法打包交付";
            result.Remediation = "修复发布错误；发布命令应写入 CI/CD 流水线并在容器镜像构建前执行";
            foreach (var line in ExtractErrorLines(run.Output, 5))
                result.Evidence.Add(new Evidence { File = line });
        }
        return result;
    }

    private static CheckResult CheckWarnings(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "BLD-05",
            Title = "编译警告数量受控",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可维护性"
        };

        if (ctx.Options.SkipBuild)
        {
            result.Status = CheckStatus.Skipped;
            result.Message = "已通过 --skip-build 跳过";
            return result;
        }

        var run = ctx.Runner.Run(
            "dotnet",
            new[] { "build", "Clinic.sln", "-c", "Release", "--nologo", "-v", "m", "--no-restore" },
            ctx.Root,
            900);
        var text = run.Output;
        var match = WarningCount.Match(text);
        var warnings = match.Success
            ? int.Parse(match.Groups[1].Value)
            : WarningLine.Matches(text).Count;

        result.Metric = warnings;
        result.Unit = "warning";
        result.Threshold = 20;

        if (warnings == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "Release 构建零警告";
        }
        else if (warnings <= 20)
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"存在 {warnings} 条编译警告，处于可接受范围（阈值 20）";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"存在 {warnings} 条编译警告，超过阈值 20，存在隐藏缺陷风险";
            result.Remediation = "逐条清理 Nullable/未使用变量/过时 API 警告，必要时开启 TreatWarningsAsErrors";
        }
        return result;
    }

    private static IEnumerable<string> ExtractErrorLines(string output, int max) =>
        output.Split('\n')
            .Select(l => l.Trim())
            .Where(l => ErrorLine.IsMatch(l) || l.StartsWith("Build FAILED", StringComparison.OrdinalIgnoreCase))
            .Distinct()
            .Take(max);
}
