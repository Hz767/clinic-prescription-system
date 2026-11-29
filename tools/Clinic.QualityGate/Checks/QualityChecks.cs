using System.Text.RegularExpressions;
using Clinic.QualityGate.Core;

namespace Clinic.QualityGate.Checks;

/// <summary>代码质量维度：异常处理、异步规范、金额精度、注释债务、静态分析配置。</summary>
public static class QualityChecks
{
    public static CheckCategory Run(GateContext ctx)
    {
        var category = new CheckCategory
        {
            Id = "code",
            Name = "代码质量",
            Weight = 8,
            Description = "异常处理完整性、异步规范、金额类型正确性、技术债与静态分析配置"
        };

        category.Results.Add(CheckEmptyCatch(ctx));
        category.Results.Add(CheckAsyncVoid(ctx));
        category.Results.Add(CheckMoneyType(ctx));
        category.Results.Add(CheckTechnicalDebt(ctx));
        category.Results.Add(CheckWriteLine(ctx));
        category.Results.Add(CheckLargeFiles(ctx));
        category.Results.Add(CheckNullable(ctx));
        category.Results.Add(CheckStaticAnalysis(ctx));
        return category;
    }

    private static CheckResult CheckEmptyCatch(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "QAL-01",
            Title = "无空 catch 吞掉异常",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 可靠性"
        };

        var rawEvidence = ctx.Scan(
            new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.Compiled),
            new[] { "src", "web/backend/src", "tests" },
            new[] { ".cs" },
            max: 30);

        // 取消异常的空捕获属于可接受的显式处理，不计入缺陷
        var evidence = rawEvidence
            .Where(e => !e.Snippet.Contains("OperationCanceledException", StringComparison.Ordinal) &&
                        !e.Snippet.Contains("TaskCanceledException", StringComparison.Ordinal))
            .Take(15)
            .ToList();

        if (evidence.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "未发现空 catch 块";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"发现 {evidence.Count} 处空 catch，异常被静默吞掉，故障不可观测";
            result.Remediation = "至少记录 ILogger 并决定是否重抛；无法处理的异常不得空捕获";
            result.Evidence.AddRange(evidence);
        }
        return result;
    }

    private static CheckResult CheckAsyncVoid(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "QAL-02",
            Title = "除事件处理器外无 async void",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可靠性"
        };

        var evidence = ctx.Scan(
            new Regex(@"\basync\s+void\s+(?!.*_(Click|Loaded|Unloaded|Closing|Closed|SelectionChanged|Checked|Unchecked|TextChanged)\b)", RegexOptions.Compiled),
            new[] { "src", "web/backend/src" },
            new[] { ".cs" },
            max: 15);

        if (evidence.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "未发现不可等待的 async void 方法（事件处理器除外）";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"发现 {evidence.Count} 处 async void，异常无法被调用方捕获";
            result.Remediation = "改为 async Task；确需 async void 的事件处理器内部必须 try/catch 全量兜底";
            result.Evidence.AddRange(evidence);
        }
        return result;
    }

    private static CheckResult CheckMoneyType(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "QAL-03",
            Title = "金额计算使用 decimal 而非 double",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 功能性（数值准确性）/ 医疗计费合规"
        };

        var files = ctx.Files("src/Clinic.Domain", ".cs")
            .Concat(ctx.Files("src/Clinic.Application", ".cs"))
            .Where(f => Regex.IsMatch(f.Text, @"Amount|Price|Fee|Subtotal|金额|费用", RegexOptions.IgnoreCase))
            .ToList();

        var evidence = ctx.ScanFiles(
            files,
            new Regex(@"\bdouble\b", RegexOptions.Compiled),
            max: 15);

        if (evidence.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "领域/应用层的金额相关文件未使用 double，精度风险可控";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"金额相关文件中发现 {evidence.Count} 处 double 使用，可能造成分位误差";
            result.Remediation = "金额统一使用 decimal，并在展示/入参边界显式转换与四舍五入";
            result.Evidence.AddRange(evidence);
        }
        return result;
    }

    private static CheckResult CheckTechnicalDebt(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "QAL-04",
            Title = "技术债标记数量受控",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可维护性"
        };

        var evidence = ctx.Scan(
            new Regex(@"\b(TODO|FIXME|HACK|XXX)\b", RegexOptions.Compiled),
            new[] { "src", "web/backend/src", "web/frontend/src" },
            new[] { ".cs", ".ts", ".tsx" },
            max: 200);

        result.Metric = evidence.Count;
        result.Unit = "处";
        result.Threshold = 30;
        if (evidence.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "无 TODO/FIXME/HACK 标记";
        }
        else if (evidence.Count <= 30)
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"存在 {evidence.Count} 处技术债标记，处于可接受范围（阈值 30）";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"存在 {evidence.Count} 处技术债标记，超过阈值 30";
            result.Remediation = "将 TODO 转为 Issue 跟踪并排期清理，避免遗留实现进入生产";
            foreach (var item in evidence.Take(10))
                result.Evidence.Add(item);
        }
        return result;
    }

    private static CheckResult CheckWriteLine(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "QAL-05",
            Title = "生产代码使用日志框架而非控制台输出",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可维护性/可观测性"
        };

        var evidence = ctx.Scan(
            new Regex(@"Console\.WriteLine|Debug\.WriteLine", RegexOptions.Compiled),
            new[] { "src", "web/backend/src" },
            new[] { ".cs" },
            filter: f => !f.RelativePath.Contains("AiScribe", StringComparison.OrdinalIgnoreCase),
            max: 15);

        if (evidence.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "未发现 Console/Debug 输出，日志统一走 ILogger";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"发现 {evidence.Count} 处 Console/Debug 输出，生产环境不可采集";
            result.Remediation = "替换为 ILogger 并配置日志落盘/集中采集";
            result.Evidence.AddRange(evidence);
        }
        return result;
    }

    private static CheckResult CheckLargeFiles(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "QAL-06",
            Title = "源文件规模可控（可维护性）",
            Severity = Severity.Info,
            Standard = "ISO/IEC 25010 可维护性"
        };

        var large = ctx.Files("src", ".cs")
            .Concat(ctx.Files("web/backend/src", ".cs"))
            .Where(f => f.Lines.Length > 1000)
            .OrderByDescending(f => f.Lines.Length)
            .Take(5)
            .ToList();

        result.Metric = large.Count;
        result.Unit = "文件";
        result.Status = CheckStatus.Passed;
        result.Message = large.Count == 0
            ? "无超过 1000 行的源文件"
            : $"存在 {large.Count} 个超过 1000 行的文件（最大 {large.Max(f => f.Lines.Length)} 行），建议按职责拆分";
        foreach (var file in large)
            result.Evidence.Add(new Evidence { File = $"{file.RelativePath}（{file.Lines.Length} 行）" });
        return result;
    }

    private static CheckResult CheckNullable(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "QAL-07",
            Title = "全部项目启用可空引用类型",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可靠性"
        };

        var projects = ctx.AllProjectFiles().ToList();
        var missing = projects
            .Where(p => !Regex.IsMatch(p.Text, @"<Nullable>\s*enable\s*</Nullable>", RegexOptions.IgnoreCase))
            .ToList();

        result.Metric = projects.Count;
        result.Unit = "项目";
        if (missing.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"{projects.Count} 个项目均启用 Nullable";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"{missing.Count}/{projects.Count} 个项目未启用 Nullable";
            result.Remediation = "在 Directory.Build.props 统一开启 <Nullable>enable</Nullable>";
            foreach (var project in missing.Take(10))
                result.Evidence.Add(new Evidence { File = project.RelativePath });
        }
        return result;
    }

    private static CheckResult CheckStaticAnalysis(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "QAL-08",
            Title = "启用静态分析与代码风格强制",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可维护性"
        };

        var props = ctx.ReadText("Directory.Build.props") ?? string.Empty;
        var hasAnalysis = Regex.IsMatch(props, @"<AnalysisLevel>|<EnforceCodeStyleInBuild>|<TreatWarningsAsErrors>", RegexOptions.IgnoreCase);
        var hasEditorConfig = ctx.FileExists(".editorconfig");

        if (hasAnalysis && hasEditorConfig)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "已配置分析级别/代码风格强制，并提供 .editorconfig";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = "未完整启用静态分析：" +
                             (hasAnalysis ? "" : "缺少 AnalysisLevel/EnforceCodeStyleInBuild；") +
                             (hasEditorConfig ? "" : "缺少 .editorconfig");
            result.Remediation = "在 Directory.Build.props 开启 AnalysisLevel=latest 与 EnforceCodeStyleInBuild，并提交 .editorconfig";
        }
        return result;
    }
}
