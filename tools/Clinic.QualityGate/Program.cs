using System.Diagnostics;
using System.Text;
using Clinic.QualityGate.Checks;
using Clinic.QualityGate.Core;
using Clinic.QualityGate.Reporting;

namespace Clinic.QualityGate;

public static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch
        {
            // 某些宿主不支持修改输出编码，忽略。
        }

        var options = GateOptions.Parse(args);
        if (options.ShowHelp)
        {
            Console.WriteLine(GateOptions.Usage);
            return 0;
        }

        PrintBanner();

        GateContext ctx;
        try
        {
            ctx = new GateContext(options);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  [错误] 初始化检测上下文失败：{ex.Message}");
            return 2;
        }

        Console.WriteLine($"  仓库路径：{ctx.Root}");
        Console.WriteLine($"  项目版本：v{ctx.ProjectVersion}    提交：{ctx.Commit}{(ctx.Dirty ? "（含未提交改动）" : "")}    分支：{ctx.Branch}");
        Console.WriteLine($"  运行模式：{(options.Fast ? "快速静态检查" : "完整门禁（构建+测试+依赖+部署）")}    .NET SDK：{ctx.DotnetVersion}");
        Console.WriteLine();

        var runners = new (string Name, Func<GateContext, CheckCategory> Run)[]
        {
            ("环境与配置", EnvironmentChecks.Run),
            ("构建与编译", BuildChecks.Run),
            ("测试与覆盖率", TestChecks.Run),
            ("架构合规", ArchitectureChecks.Run),
            ("安全合规", SecurityChecks.Run),
            ("依赖与供应链", DependencyChecks.Run),
            ("代码质量", QualityChecks.Run),
            ("业务规则与数据完整性", DataChecks.Run),
            ("部署与运维就绪", DeploymentChecks.Run)
        };

        var categories = new List<CheckCategory>();
        foreach (var (name, run) in runners)
        {
            Console.WriteLine($"▌ {name}");
            var stopwatch = Stopwatch.StartNew();
            CheckCategory category;
            try
            {
                category = run(ctx);
            }
            catch (Exception ex)
            {
                category = new CheckCategory
                {
                    Id = name,
                    Name = name,
                    Weight = 1,
                    Description = "检查执行异常"
                };
                category.Results.Add(new CheckResult
                {
                    Id = "GATE-ERR",
                    Title = "检查模块执行异常",
                    Severity = Severity.Major,
                    Status = CheckStatus.Failed,
                    Standard = "工具健壮性",
                    Message = $"{name} 检查执行失败：{ex.Message}",
                    Remediation = "请执行 --verbose 查看详细日志并向维护者反馈"
                });
            }

            stopwatch.Stop();
            categories.Add(category);
            foreach (var result in category.Results)
                PrintResult(result);

            Console.WriteLine($"  └ 维度得分 {category.Score:F0} / 100    （{stopwatch.Elapsed.TotalSeconds:F1}s）");
            Console.WriteLine();
        }

        var report = new GateReport(ctx, categories);
        var (html, json, markdown) = ReportWriter.Write(report, ctx.OutputDir);

        PrintSummary(report, html, json, markdown);

        if (options.OpenReport)
        {
            try
            {
                Process.Start(new ProcessStartInfo(html) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  [提示] 无法自动打开报告：{ex.Message}");
            }
        }

        return report.ExitCode(options.FailOn);
    }

    private static void PrintBanner()
    {
        Console.WriteLine();
        Console.WriteLine("  ╔══════════════════════════════════════════════════════════════╗");
        Console.WriteLine("  ║  陈医生诊所处方系统 · 上线就绪度质量门禁 / Quality Gate        ║");
        Console.WriteLine("  ║  ISO/IEC 25010 · ISO/IEC 12207 · OWASP ASVS · 等保 2.0        ║");
        Console.WriteLine("  ╚══════════════════════════════════════════════════════════════╝");
        Console.WriteLine();
    }

    private static void PrintResult(CheckResult result)
    {
        var (label, color) = result.Status switch
        {
            CheckStatus.Passed => ("[通过]", ConsoleColor.Green),
            CheckStatus.Warning => ("[警告]", ConsoleColor.Yellow),
            CheckStatus.Failed => ("[失败]", ConsoleColor.Red),
            _ => ("[跳过]", ConsoleColor.DarkGray)
        };

        var previous = Console.ForegroundColor;
        Console.Write("  ");
        Console.ForegroundColor = color;
        Console.Write(label);
        Console.ForegroundColor = previous;
        Console.Write($" {result.Id} {result.Title}");

        var message = result.Message.Length > 96 ? result.Message[..96] + "…" : result.Message;
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine($"  —  {message}");
        Console.ForegroundColor = previous;

        if (result.Status == CheckStatus.Failed && result.Evidence.Count > 0)
        {
            foreach (var evidence in result.Evidence.Take(3))
            {
                Console.ForegroundColor = ConsoleColor.DarkGray;
                Console.WriteLine($"        · {evidence.Display} {GateContext.Trim(evidence.Snippet, 100)}");
                Console.ForegroundColor = previous;
            }
        }
    }

    private static void PrintSummary(GateReport report, string html, string json, string markdown)
    {
        var color = report.VerdictCode switch
        {
            "ready" => ConsoleColor.Green,
            "conditional" => ConsoleColor.Yellow,
            _ => ConsoleColor.Red
        };

        Console.WriteLine("  ════════════════════════════════════════════════════════════════");
        var previous = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.Write($"  结论：{report.Verdict}");
        Console.ForegroundColor = previous;
        Console.WriteLine($"    上线就绪度：{report.Score:F1} / 100");
        Console.WriteLine($"  阻断 {report.Blockers} · 重大 {report.Majors} · 一般 {report.Minors} · 警告 {report.Warnings} · 通过 {report.PassedChecks}/{report.TotalChecks} · 跳过 {report.SkippedChecks}");
        Console.WriteLine("  ────────────────────────────────────────────────────────────────");
        Console.WriteLine($"  HTML 报告：{html}");
        Console.WriteLine($"  JSON 数据：{json}");
        Console.WriteLine($"  Markdown ：{markdown}");
        Console.WriteLine("  ════════════════════════════════════════════════════════════════");
        Console.WriteLine();

        if (report.Blockers > 0)
        {
            Console.WriteLine("  阻断项清单：");
            foreach (var blocker in report.All.Where(r => r.Status == CheckStatus.Failed && r.Severity == Severity.Blocker))
                Console.WriteLine($"    ✗ {blocker.Id} {blocker.Title} — {blocker.Message}");
            Console.WriteLine();
        }
    }
}
