namespace Clinic.QualityGate.Core;

/// <summary>缺陷严重级别。Blocker 阻断上线，Major 需整改，Minor 建议优化，Info 仅提示。</summary>
public enum Severity
{
    Info = 0,
    Minor = 1,
    Major = 2,
    Blocker = 3
}

/// <summary>检查项状态。</summary>
public enum CheckStatus
{
    Passed = 0,
    Warning = 1,
    Failed = 2,
    Skipped = 3
}

/// <summary>问题证据：文件、行号与代码片段。</summary>
public sealed class Evidence
{
    public string File { get; init; } = string.Empty;
    public int Line { get; init; }
    public string Snippet { get; init; } = string.Empty;

    public string Display => Line > 0 ? $"{File}:{Line}" : File;

    public override string ToString() => string.IsNullOrWhiteSpace(Snippet) ? Display : $"{Display} — {Snippet}";
}

/// <summary>单条检查项结果。</summary>
public sealed class CheckResult
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required Severity Severity { get; set; }

    /// <summary>对应的质量标准条款，例如 ISO/IEC 25010 安全性。</summary>
    public string Standard { get; init; } = string.Empty;

    public CheckStatus Status { get; set; } = CheckStatus.Passed;
    public string Message { get; set; } = string.Empty;
    public string Remediation { get; set; } = string.Empty;
    public double? Metric { get; set; }
    public double? Threshold { get; set; }
    public string? Unit { get; set; }
    public TimeSpan Duration { get; set; }
    public List<Evidence> Evidence { get; } = new();

    public bool IsProblem => Status is CheckStatus.Failed or CheckStatus.Warning;

    /// <summary>类别得分扣分：失败按严重度全额扣分，警告减半，跳过不扣分。</summary>
    public double Deduction => Status switch
    {
        CheckStatus.Passed => 0,
        CheckStatus.Skipped => 0,
        CheckStatus.Warning => Weight(Severity) * 0.5,
        _ => Weight(Severity)
    };

    public static double Weight(Severity severity) => severity switch
    {
        Severity.Blocker => 50,
        Severity.Major => 20,
        Severity.Minor => 6,
        _ => 2
    };
}

/// <summary>检查类别（对应一个质量维度）。</summary>
public sealed class CheckCategory
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required double Weight { get; init; }
    public string Description { get; init; } = string.Empty;
    public List<CheckResult> Results { get; } = new();

    public double Score => Math.Clamp(100 - Results.Sum(r => r.Deduction), 0, 100);

    public int CountFailed(Severity severity) =>
        Results.Count(r => r.Status == CheckStatus.Failed && r.Severity == severity);

    public int CountProblems(Severity severity) =>
        Results.Count(r => r.IsProblem && r.Severity == severity);
}

/// <summary>门禁总报告：汇总得分、结论与阻断项。</summary>
public sealed class GateReport
{
    public GateReport(GateContext context, List<CheckCategory> categories)
    {
        Context = context;
        Categories = categories;
    }

    public GateContext Context { get; }
    public List<CheckCategory> Categories { get; }

    public IEnumerable<CheckResult> All => Categories.SelectMany(c => c.Results);
    public int TotalChecks => All.Count();
    public int PassedChecks => All.Count(r => r.Status == CheckStatus.Passed);
    public int SkippedChecks => All.Count(r => r.Status == CheckStatus.Skipped);
    public int Blockers => All.Count(r => r.Status == CheckStatus.Failed && r.Severity == Severity.Blocker);
    public int Majors => All.Count(r => r.Status == CheckStatus.Failed && r.Severity == Severity.Major);
    public int Minors => All.Count(r => r.Status == CheckStatus.Failed && r.Severity == Severity.Minor);
    public int Warnings => All.Count(r => r.Status == CheckStatus.Warning);

    public double Score
    {
        get
        {
            var weightSum = Categories.Sum(c => c.Weight);
            return weightSum <= 0 ? 0 : Math.Round(Categories.Sum(c => c.Weight * c.Score) / weightSum, 1);
        }
    }

    public string VerdictCode => Blockers > 0 ? "blocked"
        : Majors > 0 || Score < 85 ? "conditional"
        : "ready";

    public string Verdict => VerdictCode switch
    {
        "blocked" => "不可上线",
        "conditional" => "有条件通过（需整改）",
        _ => "可以上线"
    };

    /// <summary>按 --fail-on 参数决定进程退出码，便于 CI 门禁使用。</summary>
    public int ExitCode(string failOn)
    {
        if (Blockers > 0) return 1;
        if (string.Equals(failOn, "major", StringComparison.OrdinalIgnoreCase) && Majors > 0) return 1;
        return 0;
    }
}
