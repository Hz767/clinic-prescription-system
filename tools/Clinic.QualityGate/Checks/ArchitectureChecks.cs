using System.Text.RegularExpressions;
using Clinic.QualityGate.Core;

namespace Clinic.QualityGate.Checks;

/// <summary>架构维度：分层依赖方向、应用层纯净性、表现层数据访问边界、内核复用一致性。</summary>
public static class ArchitectureChecks
{
    private static readonly Dictionary<string, string[]> ForbiddenReferences = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Clinic.Domain"] = new[] { "Clinic.Application", "Clinic.Infrastructure", "Clinic.Infrastructure.Web", "Clinic.Presentation", "Clinic.Api", "Clinic.AiScribe" },
        ["Clinic.Shared"] = new[] { "Clinic.Application", "Clinic.Infrastructure", "Clinic.Infrastructure.Web", "Clinic.Presentation", "Clinic.Api", "Clinic.AiScribe" },
        ["Clinic.Application"] = new[] { "Clinic.Infrastructure", "Clinic.Infrastructure.Web", "Clinic.Presentation", "Clinic.Api", "Clinic.AiScribe" },
        ["Clinic.Infrastructure"] = new[] { "Clinic.Presentation", "Clinic.Api" },
        ["Clinic.Infrastructure.Web"] = new[] { "Clinic.Presentation", "Clinic.Api" },
        ["Clinic.UnitTests"] = new[] { "Clinic.Infrastructure", "Clinic.Infrastructure.Web", "Clinic.Presentation", "Clinic.Api" }
    };

    public static CheckCategory Run(GateContext ctx)
    {
        var category = new CheckCategory
        {
            Id = "arch",
            Name = "架构合规",
            Weight = 12,
            Description = "Clean Architecture 分层依赖方向、边界隔离与 Web 内核零复制复用"
        };

        category.Results.Add(CheckDependencyDirection(ctx));
        category.Results.Add(CheckApplicationPurity(ctx));
        category.Results.Add(CheckPresentationBoundary(ctx));
        category.Results.Add(CheckMessageBoxUsage(ctx));
        category.Results.Add(CheckCodeBehind(ctx));
        category.Results.Add(CheckKernelReuse(ctx));
        return category;
    }

    private static CheckResult CheckDependencyDirection(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "ARC-01",
            Title = "分层项目引用方向合法",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 可维护性"
        };

        var violations = new List<string>();
        foreach (var project in ctx.AllProjectFiles())
        {
            var projectName = Path.GetFileNameWithoutExtension(project.FullPath);
            if (!ForbiddenReferences.TryGetValue(projectName, out var forbidden)) continue;

            foreach (Match match in Regex.Matches(project.Text, @"ProjectReference\s+Include=""([^""]+)"""))
            {
                var referenced = Path.GetFileNameWithoutExtension(match.Groups[1].Value);
                if (forbidden.Contains(referenced, StringComparer.OrdinalIgnoreCase))
                {
                    violations.Add($"{project.RelativePath}: {projectName} → {referenced}");
                }
            }
        }

        if (violations.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "所有项目引用均符合 Presentation → Application → Domain ← Infrastructure 依赖方向";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"发现 {violations.Count} 处非法项目引用";
            result.Remediation = "移除逆向依赖，通过 Domain 接口 + Infrastructure 实现的方式解耦";
            foreach (var item in violations.Take(10))
                result.Evidence.Add(new Evidence { File = item });
        }
        return result;
    }

    private static CheckResult CheckApplicationPurity(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "ARC-02",
            Title = "应用层不依赖基础设施实现",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 可维护性"
        };

        var evidence = ctx.Scan(
            new Regex(@"using\s+Clinic\.Infrastructure[\.\w]*\s*;|Clinic\.Infrastructure\.", RegexOptions.Compiled),
            new[] { "src/Clinic.Application" },
            new[] { ".cs" },
            max: 15);

        if (evidence.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "Application 层未出现 Infrastructure 命名空间引用，依赖倒置成立";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"Application 层直接引用 Infrastructure 共 {evidence.Count} 处";
            result.Remediation = "将实现细节下沉到 Infrastructure，Application 仅依赖 Domain 定义的接口";
            result.Evidence.AddRange(evidence);
        }
        return result;
    }

    private static CheckResult CheckPresentationBoundary(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "ARC-03",
            Title = "表现层不直接操作数据库/仓储",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 可维护性 / 安全合规"
        };

        // App.xaml.cs 是组合根，允许注册 Infrastructure；其余表现层代码不得直接触达数据层
        var evidence = ctx.Scan(
            new Regex(@"ClinicDbContext|IRepository\s*<|new\s+SqliteConnection|\.Database\.", RegexOptions.Compiled),
            new[] { "src/Clinic.Presentation" },
            new[] { ".cs" },
            filter: f => !f.RelativePath.EndsWith("App.xaml.cs", StringComparison.OrdinalIgnoreCase),
            max: 20);

        if (evidence.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "ViewModels/Views 均通过 Application 服务访问数据，未绕过业务层";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"表现层存在 {evidence.Count} 处直接数据访问";
            result.Remediation = "改为注入 Application 层服务（含权限校验与审计），DbContext 仅保留在组合根与服务端";
            result.Evidence.AddRange(evidence);
        }
        return result;
    }

    private static CheckResult CheckMessageBoxUsage(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "ARC-04",
            Title = "UI 提示统一走 IDialogService",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可维护性"
        };

        var evidence = ctx.Scan(
            new Regex(@"MessageBox\.Show\s*\(", RegexOptions.Compiled),
            new[] { "src/Clinic.Presentation" },
            new[] { ".cs" },
            filter: f => !f.RelativePath.EndsWith("DialogService.cs", StringComparison.OrdinalIgnoreCase),
            max: 15);

        if (evidence.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "未发现直接调用 MessageBox，UI 提示已抽象";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"发现 {evidence.Count} 处直接 MessageBox.Show，违反可测试性约束";
            result.Remediation = "统一替换为 IDialogService，便于单元测试与统一交互风格";
            result.Evidence.AddRange(evidence);
        }
        return result;
    }

    private static CheckResult CheckCodeBehind(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "ARC-05",
            Title = "XAML 代码后台无业务逻辑",
            Severity = Severity.Minor,
            Standard = "ISO/IEC 25010 可维护性"
        };

        var files = ctx.Files("src/Clinic.Presentation", ".cs")
            .Where(f => f.RelativePath.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var evidence = ctx.ScanFiles(
            files,
            new Regex(@"ClinicDbContext|IRepository\s*<|_repository|_patientService|_prescriptionService", RegexOptions.Compiled),
            max: 15);

        if (evidence.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = $"{files.Count} 个代码后台文件仅承担视图装配，未发现业务服务/仓储调用";
        }
        else
        {
            result.Status = CheckStatus.Warning;
            result.Message = $"代码后台中发现 {evidence.Count} 处业务层调用";
            result.Remediation = "将逻辑迁移到对应 ViewModel，代码后台仅保留 InitializeComponent 与纯视图事件";
            result.Evidence.AddRange(evidence);
        }
        return result;
    }

    private static CheckResult CheckKernelReuse(GateContext ctx)
    {
        var result = new CheckResult
        {
            Id = "ARC-06",
            Title = "Web 版通过引用复用内核、无源码复制",
            Severity = Severity.Major,
            Standard = "ISO/IEC 25010 可维护性"
        };

        var copies = ctx.Scan(
            new Regex(@"namespace\s+Clinic\.(Domain|Application|Shared)\b", RegexOptions.Compiled),
            new[] { "web/backend/src" },
            new[] { ".cs" },
            max: 10);

        var apiProject = ctx.ReadText("web/backend/src/Clinic.Api/Clinic.Api.csproj") ?? string.Empty;
        var referencesKernel = apiProject.Contains(@"src\Clinic.Domain", StringComparison.OrdinalIgnoreCase) &&
                               apiProject.Contains(@"src\Clinic.Application", StringComparison.OrdinalIgnoreCase);

        if (copies.Count == 0 && referencesKernel)
        {
            result.Status = CheckStatus.Passed;
            result.Message = "Web 后端通过 ProjectReference 复用 Domain/Application，未发现内核源码复制";
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = copies.Count > 0
                ? $"Web 后端出现 {copies.Count} 处内核命名空间定义，存在双份实现漂移风险"
                : "Web 后端未通过 ProjectReference 引用内核层";
            result.Remediation = "删除复制代码，改为 ProjectReference 链接 src/Clinic.Domain 与 src/Clinic.Application";
            result.Evidence.AddRange(copies);
        }
        return result;
    }
}
