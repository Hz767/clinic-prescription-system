using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Clinic.QualityGate.Core;

namespace Clinic.QualityGate.Checks;

/// <summary>测试维度：单元测试、覆盖率、集成测试、测试资产完备性。</summary>
public static class TestChecks
{
    private static readonly Regex PassedSummary = new(
        @"Passed!\s*-\s*Failed:\s*(\d+),\s*Passed:\s*(\d+),\s*Skipped:\s*(\d+),\s*Total:\s*(\d+)",
        RegexOptions.Compiled);

    private static readonly Regex IntegrationSummary = new(
        @"测试结果：\s*(\d+)\s*项，通过\s*(\d+)\s*项，失败\s*(\d+)\s*项",
        RegexOptions.Compiled);

    public static CheckCategory Run(GateContext ctx)
    {
        var category = new CheckCategory
        {
            Id = "test",
            Name = "测试与覆盖率",
            Weight = 20,
            Description = "核心业务规则的自动化回归能力、代码覆盖率与测试资产完整性"
        };

        var unit = RunUnitTests(ctx, out var coverage);
        category.Results.Add(unit);
        category.Results.Add(coverage);
        category.Results.Add(RunIntegrationTests(ctx));
        category.Results.Add(CheckApiTests(ctx));
        category.Results.Add(CheckFrontendTests(ctx));
        category.Results.Add(CheckTestScale(ctx));
        return category;
    }

    private static CheckResult RunUnitTests(GateContext ctx, out CheckResult coverageResult)
    {
        var result = new CheckResult
        {
            Id = "TST-01",
            Title = "单元测试全部通过",
            Severity = Severity.Blocker,
            Standard = "ISO/IEC 25010 可靠性"
        };
        coverageResult = new CheckResult
        {
            Id = "TST-02",
            Title = "单元测试行覆盖率达标",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 可靠性/可维护性"
        };

        if (ctx.Options.SkipTests)
        {
            result.Status = CheckStatus.Skipped;
            result.Message = "已通过 --skip-tests 跳过";
            coverageResult.Status = CheckStatus.Skipped;
            coverageResult.Message = "已通过 --skip-tests 跳过";
            return result;
        }

        var resultsDir = Path.Combine(ctx.ArtifactsDir, "testresults", "unit");
        if (Directory.Exists(resultsDir)) Directory.Delete(resultsDir, recursive: true);
        Directory.CreateDirectory(resultsDir);

        var args = new List<string>
        {
            "test", "tests/Clinic.UnitTests/Clinic.UnitTests.csproj",
            "-c", "Release", "--nologo",
            "--logger", "trx",
            "--results-directory", resultsDir,
            "--collect", "XPlat Code Coverage"
        };
        if (ctx.MainBuildPassed) args.Add("--no-build");

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var run = ctx.Runner.Run("dotnet", args, ctx.Root, 900, ctx.LogLine);
        stopwatch.Stop();
        result.Duration = stopwatch.Elapsed;

        var trx = FindNewest(resultsDir, "*.trx");
        var counts = trx != null ? ReadTrxCounters(trx) : null;

        if (counts == null)
        {
            var summary = PassedSummary.Match(run.Output);
            if (summary.Success)
            {
                counts = new TestCounts(
                    int.Parse(summary.Groups[4].Value),
                    int.Parse(summary.Groups[2].Value),
                    int.Parse(summary.Groups[1].Value),
                    int.Parse(summary.Groups[3].Value));
            }
        }

        if (run.Ok && counts is { Failed: 0 })
        {
            result.Status = CheckStatus.Passed;
            result.Metric = counts.Total;
            result.Unit = "用例";
            result.Message = $"单元测试通过 {counts.Passed}/{counts.Total}，跳过 {counts.Skipped}，用时 {stopwatch.Elapsed.TotalSeconds:F1}s";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = run.TimedOut
                ? "单元测试执行超时（>15 分钟）"
                : counts == null
                    ? $"单元测试执行失败（退出码 {run.ExitCode}），无法解析测试结果"
                    : $"单元测试失败 {counts.Failed} 项（通过 {counts.Passed}/{counts.Total}）";
            result.Remediation = "修复失败用例；门禁要求单元测试 100% 通过后才允许发布";
            if (counts != null) result.Metric = counts.Total;
            result.Unit = "用例";

            if (trx != null)
            {
                foreach (var failure in ReadTrxFalures(trx, 6))
                    result.Evidence.Add(new Evidence { File = failure });
            }
            else
            {
                foreach (var line in run.Output.Split('\n')
                             .Where(l => l.Contains("error", StringComparison.OrdinalIgnoreCase))
                             .Take(5))
                    result.Evidence.Add(new Evidence { File = line.Trim() });
            }
        }

        // ── 覆盖率 ──
        var coverageFile = FindNewest(resultsDir, "coverage.cobertura.xml");
        var minCoverage = ReadCoverageThreshold();
        coverageResult.Threshold = minCoverage;
        coverageResult.Unit = "%";

        if (coverageFile == null)
        {
            coverageResult.Status = CheckStatus.Warning;
            coverageResult.Message = "未生成覆盖率报告（coverage.cobertura.xml），无法量化测试有效性";
            coverageResult.Remediation = "确认 coverlet.collector 已启用，并使用 --collect:\"XPlat Code Coverage\" 运行测试";
            return result;
        }

        var rate = ReadLineRate(coverageFile);
        if (rate == null)
        {
            coverageResult.Status = CheckStatus.Warning;
            coverageResult.Message = "覆盖率报告无法解析";
            return result;
        }

        var percent = Math.Round(rate.Value * 100, 1);
        coverageResult.Metric = percent;
        if (percent >= minCoverage)
        {
            coverageResult.Status = CheckStatus.Passed;
            coverageResult.Message = $"行覆盖率 {percent}%，达到门禁阈值 {minCoverage}%";
        }
        else
        {
            coverageResult.Status = CheckStatus.Failed;
            coverageResult.Message = $"行覆盖率仅 {percent}%，低于门禁阈值 {minCoverage}%";
            coverageResult.Remediation = "优先为金额计算、权限校验、处方状态机、库存扣减补充单元测试，再逐步提升覆盖率";
            coverageResult.Evidence.Add(new Evidence { File = ctx.Relative(coverageFile) });
        }
        return result;
    }

    private static CheckResult RunIntegrationTests(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "TST-03",
            Title = "端到端业务集成测试通过",
            Severity = Severity.Blocker,
            Standard = "ISO/IEC 25010 功能性/可靠性"
        };

        if (ctx.Options.SkipTests)
        {
            result.Status = CheckStatus.Skipped;
            result.Message = "已通过 --skip-tests 跳过";
            return result;
        }

        var args = new List<string>
        {
            "run", "--project", "tests/Clinic.IntegrationTests/Clinic.IntegrationTests.csproj",
            "-c", "Release", "--nologo"
        };
        if (ctx.MainBuildPassed) args.Add("--no-build");

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var run = ctx.Runner.Run("dotnet", args, ctx.Root, 900, ctx.LogLine);
        stopwatch.Stop();
        result.Duration = stopwatch.Elapsed;

        var match = IntegrationSummary.Match(run.Output);
        if (run.Ok && match.Success)
        {
            var total = int.Parse(match.Groups[1].Value);
            var passed = int.Parse(match.Groups[2].Value);
            var failed = int.Parse(match.Groups[3].Value);
            result.Metric = total;
            result.Unit = "场景";
            result.Status = failed == 0 ? CheckStatus.Passed : CheckStatus.Failed;
            result.Message = $"业务场景通过 {passed}/{total}，失败 {failed}，用时 {stopwatch.Elapsed.TotalSeconds:F1}s";
            if (failed > 0)
            {
                result.Remediation = "修复失败场景（处方开立、过敏拦截、库存扣减、作废退款等）后再上线";
                foreach (var line in run.Output.Split('\n')
                             .Where(l => l.Contains('✗') || l.Contains("失败 —"))
                             .Take(6))
                    result.Evidence.Add(new Evidence { File = line.Trim() });
            }
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = run.TimedOut
                ? "集成测试执行超时（>15 分钟）"
                : "集成测试运行失败或未输出统计结果";
            result.Remediation = "检查集成测试宿主的临时数据库初始化与 DI 注册；该测试覆盖处方/收费/发药主链路，是上线阻断项";
            var tail = run.Output.Split('\n').Where(l => !string.IsNullOrWhiteSpace(l)).TakeLast(8);
            foreach (var line in tail)
                result.Evidence.Add(new Evidence { File = line.Trim() });
        }
        return result;
    }

    private static CheckResult CheckApiTests(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "TST-04",
            Title = "Web API 具备自动化测试",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 可靠性"
        };

        var files = ctx.Files("tests", ".cs", ".csproj").ToList();
        var hasApiTest = files.Any(f =>
            f.Text.Contains("WebApplicationFactory", StringComparison.Ordinal) ||
            f.Text.Contains("Microsoft.AspNetCore.Mvc.Testing", StringComparison.Ordinal)) ||
            (ctx.ReadText("tests/Clinic.IntegrationTests/Clinic.IntegrationTests.csproj")?.Contains("Clinic.Api") ?? false);

        if (!hasApiTest)
        {
            result.Status = CheckStatus.Failed;
            result.Message = "未发现 Web API 自动化测试（无 WebApplicationFactory / Mvc.Testing 引用）";
            result.Remediation = "新增 WebApi.Tests 项目，覆盖登录鉴权、患者/处方 CRUD、权限越权访问与健康检查";
            return result;
        }

        // 测试项目存在时必须实际执行，避免“有资产但从未运行”的假绿
        const string projectPath = "tests/Clinic.WebApiTests/Clinic.WebApiTests.csproj";
        if (!File.Exists(Path.Combine(ctx.Root, projectPath)) || ctx.Options.SkipTests)
        {
            result.Status = CheckStatus.Passed;
            result.Message = ctx.Options.SkipTests
                ? "已通过 --skip-tests 跳过 Web API 测试执行"
                : "存在针对 Web API 的自动化测试资产";
            return result;
        }

        var resultsDir = Path.Combine(ctx.ArtifactsDir, "testresults", "webapi");
        if (Directory.Exists(resultsDir)) Directory.Delete(resultsDir, recursive: true);
        Directory.CreateDirectory(resultsDir);

        var args = new List<string>
        {
            "test", projectPath, "-c", "Release", "--nologo",
            "--logger", "trx", "--results-directory", resultsDir
        };

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var run = ctx.Runner.Run("dotnet", args, ctx.Root, 900, ctx.LogLine);
        stopwatch.Stop();
        result.Duration = stopwatch.Elapsed;

        var trx = FindNewest(resultsDir, "*.trx");
        var counts = trx != null ? ReadTrxCounters(trx) : null;

        if (run.Ok && counts is { Failed: 0, Total: > 0 })
        {
            result.Status = CheckStatus.Passed;
            result.Metric = counts.Total;
            result.Unit = "用例";
            result.Message = $"Web API 测试通过 {counts.Passed}/{counts.Total}（鉴权管线与端点契约）";
        }
        else if (counts is { Total: 0 })
        {
            result.Status = CheckStatus.Failed;
            result.Message = "Web API 测试项目未执行任何用例";
            result.Remediation = "补充健康检查、未授权访问、令牌校验等端点测试";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = run.TimedOut
                ? "Web API 测试执行超时（>15 分钟）"
                : counts == null
                    ? $"Web API 测试执行失败（退出码 {run.ExitCode}）"
                    : $"Web API 测试失败 {counts.Failed} 项（通过 {counts.Passed}/{counts.Total}）";
            result.Remediation = "修复失败的 API 测试，确保鉴权与端点契约符合预期";
            if (trx != null)
            {
                foreach (var failure in ReadTrxFalures(trx, 6))
                    result.Evidence.Add(new Evidence { File = failure });
            }
        }
        return result;
    }

    private static CheckResult CheckFrontendTests(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "TST-05",
            Title = "前端具备自动化测试能力",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可靠性"
        };

        var packageJson = ctx.ReadText("web/frontend/package.json");
        if (packageJson == null)
        {
            result.Status = CheckStatus.Skipped;
            result.Message = "未找到前端 package.json";
            return result;
        }

        var hasTestScript = Regex.IsMatch(packageJson, "\"test\"\\s*:");
        var hasFramework = Regex.IsMatch(packageJson, "\"(vitest|jest|playwright|cypress)\"");
        if (hasTestScript && hasFramework)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "前端已配置单元/E2E 测试脚本";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = "前端未配置测试框架与测试脚本，UI 回归完全依赖人工";
            result.Remediation = "引入 Vitest + React Testing Library 覆盖登录、处方开立等关键页面，并接入 CI";
        }
        return result;
    }

    private static CheckResult CheckTestScale(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "TST-06",
            Title = "测试用例规模满足回归需要",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可维护性"
        };

        var unitFiles = ctx.Files("tests/Clinic.UnitTests", ".cs").ToList();
        var factCount = unitFiles.Sum(f =>
            Regex.Matches(f.Text, @"\[(Fact|Theory)\]").Count +
            Regex.Matches(f.Text, @"\[InlineData\(").Count);

        result.Metric = factCount;
        result.Unit = "用例声明";
        result.Threshold = 20;
        if (factCount >= 20)
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"单元测试声明数量 {factCount}，具备基本回归能力";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"单元测试声明仅 {factCount} 条，低于建议值 20，关键业务规则回归覆盖不足";
            result.Remediation = "按业务模块补充测试：处方金额、库存 FIFO、权限、审计哈希链、状态机流转";
        }
        return result;
    }

    private static string? FindNewest(string dir, string pattern)
    {
        if (!Directory.Exists(dir)) return null;
        return Directory.GetFiles(dir, pattern, SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static TestCounts? ReadTrxCounters(string trxPath)
    {
        try
        {
            var doc = XDocument.Load(trxPath);
            var counters = doc.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "Counters");
            if (counters == null) return null;

            int Get(string name) =>
                int.TryParse(counters.Attribute(name)?.Value, out var value) ? value : 0;

            return new TestCounts(Get("total"), Get("passed"), Get("failed"), Get("notExecuted"));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static IEnumerable<string> ReadTrxFalures(string trxPath, int max)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Load(trxPath);
        }
        catch (Exception)
        {
            yield break;
        }

        var results = doc.Descendants()
            .Where(e => e.Name.LocalName == "UnitTestResult" &&
                        string.Equals((string?)e.Attribute("outcome"), "Failed", StringComparison.OrdinalIgnoreCase))
            .Take(max);

        foreach (var result in results)
        {
            var name = (string?)result.Attribute("testName") ?? "未知用例";
            var message = result.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "Message")?.Value
                .Split('\n').FirstOrDefault()?.Trim() ?? string.Empty;
            yield return $"{name} — {message}";
        }
    }

    private static double? ReadLineRate(string coveragePath)
    {
        try
        {
            var doc = XDocument.Load(coveragePath);
            var root = doc.Root;
            var value = root?.Attribute("line-rate")?.Value;
            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var rate)
                ? rate
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static double ReadCoverageThreshold()
    {
        var raw = Environment.GetEnvironmentVariable("QG_MIN_COVERAGE");
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : 50;
    }

    private sealed record TestCounts(int Total, int Passed, int Failed, int Skipped);
}
