using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Clinic.QualityGate.Core;

namespace Clinic.QualityGate.Reporting;

/// <summary>报告输出：自包含 HTML、机器可读 JSON、可提交的 Markdown。</summary>
public static class ReportWriter
{
    public static (string Html, string Json, string Markdown) Write(GateReport report, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var htmlPath = Path.Combine(outputDir, "quality-gate.html");
        var jsonPath = Path.Combine(outputDir, "quality-gate.json");
        var mdPath = Path.Combine(outputDir, "QUALITY-GATE.md");

        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        File.WriteAllText(htmlPath, BuildHtml(report), encoding);
        File.WriteAllText(jsonPath, BuildJson(report), encoding);
        File.WriteAllText(mdPath, BuildMarkdown(report), encoding);
        return (htmlPath, jsonPath, mdPath);
    }

    private static string BuildHtml(GateReport report)
    {
        var ctx = report.Context;
        var sb = new StringBuilder();
        var duration = DateTime.Now - ctx.StartedAt;
        var verdictClass = report.VerdictCode;
        var ringColor = verdictClass switch { "ready" => "#0f766e", "conditional" => "#d97706", _ => "#dc2626" };

        sb.Append($"""
            <!DOCTYPE html>
            <html lang="zh-CN">
            <head>
            <meta charset="UTF-8">
            <meta name="viewport" content="width=device-width, initial-scale=1.0">
            <title>上线就绪度检测报告 — 陈医生诊所处方系统</title>
            <style>
            {Css}
            </style>
            </head>
            <body>
            <main class="page">

              <header class="hero">
                <div class="eyebrow">SOFTWARE QUALITY GATE · 上线前全面检测</div>
                <h1>陈医生诊所处方系统<br><span>上线就绪度检测报告</span></h1>
                <div class="meta">
                  <span>版本 v{E(ctx.ProjectVersion)}</span>
                  <span>提交 {E(ctx.Commit)}{(ctx.Dirty ? "（含未提交改动）" : "")}</span>
                  <span>分支 {E(ctx.Branch)}</span>
                  <span>{DateTime.Now:yyyy-MM-dd HH:mm:ss}</span>
                  <span>耗时 {duration.TotalSeconds:F0}s</span>
                </div>
                <div class="verdict {verdictClass}">{E(report.Verdict)}</div>
              </header>

              <section class="overview">
                <div class="score-card">
                  <div class="ring" style="--pct:{report.Score.ToString(CultureInfo.InvariantCulture)};--ring:{ringColor}">
                    <div class="ring-inner"><b>{report.Score:F1}</b><span>就绪度</span></div>
                  </div>
                  <p class="score-note">{E(ScoreNote(report))}</p>
                </div>
                <div class="stats">
                  {StatCard("阻断项", report.Blockers, "blocker")}
                  {StatCard("重大项", report.Majors, "major")}
                  {StatCard("一般项", report.Minors + report.Warnings, "minor")}
                  {StatCard("检查项", report.TotalChecks, "total", $"{report.PassedChecks} 项通过 / {report.SkippedChecks} 项跳过")}
                </div>
              </section>

              <section>
                <h2>维度得分</h2>
                <div class="cats">
                  {string.Join("\n", report.Categories.Select(CategoryBar))}
                </div>
              </section>

              <section>
                <h2>必须处理的发现</h2>
                <div class="filters">
                  <button data-filter="all" class="active">全部</button>
                  <button data-filter="blocker">阻断 {report.Blockers}</button>
                  <button data-filter="major">重大 {report.Majors}</button>
                  <button data-filter="minor">一般 {report.Minors + report.Warnings}</button>
                  <button onclick="setAll(true)">展开全部</button>
                  <button onclick="setAll(false)">收起全部</button>
                </div>
                {(report.Blockers + report.Majors == 0
                    ? "<p class=\"empty\">未发现阻断项或重大项。</p>"
                    : string.Join("\n", report.All.Where(r => r.Status == CheckStatus.Failed && r.Severity >= Severity.Major).Select(FindingCard)))}
              </section>

              <section>
                <h2>检查明细</h2>
                {string.Join("\n", report.Categories.Select(CategoryDetail))}
              </section>

              <section>
                <h2>标准映射</h2>
                <table class="mapping">
                  <thead><tr><th>质量特性 / 标准</th><th>本报告的检查覆盖</th></tr></thead>
                  <tbody>
                    <tr><td>ISO/IEC 25010 · 功能性</td><td>BLD 构建、TST 测试、DAT 业务规则（金额/计价/状态机）</td></tr>
                    <tr><td>ISO/IEC 25010 · 可靠性</td><td>TST 单元/集成测试、QAL 异常处理、DAT 事务与库存并发、DPL 健康检查</td></tr>
                    <tr><td>ISO/IEC 25010 · 安全性</td><td>SEC 全部 14 项：口令、加密、授权、注入、TLS、审计、限流</td></tr>
                    <tr><td>ISO/IEC 25010 · 可维护性</td><td>ARC 分层依赖、QAL 技术债/文件规模、DPL 文档与版本一致性</td></tr>
                    <tr><td>ISO/IEC 25010 · 可移植性</td><td>ENV SDK 锁定、BLD 发布产物、DPL 容器化</td></tr>
                    <tr><td>ISO/IEC 12207 · 配置与部署</td><td>版本一致性、数据库迁移、CI 流水线、部署/回滚文档</td></tr>
                    <tr><td>OWASP ASVS 4.0.3</td><td>2.x 身份鉴别、4.x 访问控制、5.x 输入校验、6.x 加密、9.x 传输、14.x 配置</td></tr>
                    <tr><td>OWASP Top 10 (2021)</td><td>A03 注入、A06 易受攻击组件（NuGet/npm 漏洞扫描）</td></tr>
                    <tr><td>网络安全等级保护 2.0</td><td>身份鉴别、访问控制、安全审计、数据保密性、通信传输、备份恢复</td></tr>
                  </tbody>
                </table>
              </section>

              <section>
                <h2>方法与局限</h2>
                <div class="notes">
                  <p><b>检测方式：</b>静态规则扫描（源码/配置/项目引用/正则特征）+ 动态执行（Release 构建、单元测试与覆盖率、集成测试、前端构建、dotnet publish、依赖漏洞扫描）。</p>
                  <p><b>判定规则：</b>阻断项（Blocker）≥1 即判定不可上线；重大项（Major）≥1 或综合得分 &lt; 85 判定为有条件通过；全部通过且得分 ≥ 85 判定可上线。类别得分 = 100 − Σ扣分（阻断 50 / 重大 20 / 一般 6 / 提示 2，警告减半）。</p>
                  <p><b>局限：</b>本程序是工程化门禁，不替代渗透测试、性能压测、真实业务 UAT 与合规测评。静态特征命中需人工复核；未覆盖运行时数据泄漏、第三方服务可用性、灾备演练等场景。</p>
                  <p><b>复现：</b><code>dotnet run --project tools/Clinic.QualityGate -c Release -- --profile fast</code>（静态检查）或去掉 <code>--profile fast</code> 执行完整检测。</p>
                </div>
              </section>

              <section>
                <h2>运行环境</h2>
                <table class="mapping">
                  <tbody>
                    <tr><td>仓库路径</td><td><code>{E(ctx.Root)}</code></td></tr>
                    <tr><td>.NET SDK</td><td>{E(ctx.DotnetVersion)}</td></tr>
                    <tr><td>Node / npm</td><td>{E(ctx.NodeVersion)} / {E(ctx.NpmVersion)}</td></tr>
                    <tr><td>检测程序</td><td>Clinic.QualityGate（工具工程，不参与主解决方案构建）</td></tr>
                  </tbody>
                </table>
              </section>

              <footer>
                本报告由 Clinic.QualityGate 自动生成 · 共 {report.TotalChecks} 项检查 · {report.Categories.Count} 个质量维度
              </footer>
            </main>
            <script>
            {Js}
            </script>
            </body>
            </html>
            """);

        return sb.ToString();
    }

    private static string CategoryBar(CheckCategory category)
    {
        var score = category.Score;
        var color = score >= 85 ? "#0f766e" : score >= 60 ? "#d97706" : "#dc2626";
        var failed = category.Results.Count(r => r.Status == CheckStatus.Failed);
        return $"""
            <div class="cat-row">
              <div class="cat-name">{E(category.Name)}<span>{category.Results.Count} 项 · {failed} 项未通过</span></div>
              <div class="bar"><i style="width:{score.ToString("F0", CultureInfo.InvariantCulture)}%;background:{color}"></i></div>
              <div class="cat-score" style="color:{color}">{score:F0}</div>
            </div>
            """;
    }

    private static string FindingCard(CheckResult result)
    {
        var severityClass = result.Severity == Severity.Blocker ? "blocker" : "major";
        var evidence = result.Evidence.Count == 0
            ? string.Empty
            : $"""
              <details class="ev"><summary>证据 {result.Evidence.Count} 条</summary><ul>
              {string.Join("\n", result.Evidence.Select(e => $"<li><code>{E(e.Display)}</code>{(string.IsNullOrWhiteSpace(e.Snippet) ? "" : $"<br><span>{E(e.Snippet)}</span>")}</li>"))}
              </ul></details>
              """;
        return $"""
            <article class="finding" data-sev="{severityClass}">
              <div class="finding-head">
                <span class="sev {severityClass}">{SeverityText(result.Severity)}</span>
                <span class="fid">{E(result.Id)}</span>
                <b>{E(result.Title)}</b>
              </div>
              <p>{E(result.Message)}</p>
              {(string.IsNullOrWhiteSpace(result.Remediation) ? "" : $"<p class=\"fix\"><b>整改建议：</b>{E(result.Remediation)}</p>")}
              <p class="std">{E(result.Standard)}</p>
              {evidence}
            </article>
            """;
    }

    private static string CategoryDetail(CheckCategory category)
    {
        var rows = new StringBuilder();
        foreach (var result in category.Results)
        {
            var statusClass = result.Status switch
            {
                CheckStatus.Passed => "pass",
                CheckStatus.Warning => "warn",
                CheckStatus.Failed => "fail",
                _ => "skip"
            };
            var evidence = result.Evidence.Count == 0
                ? string.Empty
                : $"<details class=\"ev\"><summary>证据 {result.Evidence.Count}</summary><ul>" +
                  string.Join("", result.Evidence.Select(e =>
                      $"<li><code>{E(e.Display)}</code>{(string.IsNullOrWhiteSpace(e.Snippet) ? "" : $" {E(e.Snippet)}")}</li>")) +
                  "</ul></details>";

            var metric = result.Metric.HasValue
                ? $"<span class=\"metric\">{result.Metric.Value.ToString("0.##", CultureInfo.InvariantCulture)}{E(result.Unit ?? "")}</span>"
                : string.Empty;

            rows.Append($"""
                <tr class="row" data-sev="{(result.Severity == Severity.Blocker ? "blocker" : result.Severity == Severity.Major ? "major" : "minor")}" data-status="{statusClass}">
                  <td class="cell-id">{E(result.Id)}</td>
                  <td class="cell-title"><b>{E(result.Title)}</b><div>{E(result.Message)}</div>{evidence}{(string.IsNullOrWhiteSpace(result.Remediation) ? "" : $"<div class=\"fix\">整改：{E(result.Remediation)}</div>")}</td>
                  <td class="cell-status"><span class="chip {statusClass}">{StatusText(result.Status)}</span>{metric}</td>
                </tr>
                """);
        }

        var failed = category.Results.Count(r => r.Status == CheckStatus.Failed);
        return $"""
            <details class="cat" open>
              <summary>
                <span class="cat-title">{E(category.Name)}</span>
                <span class="cat-desc">{E(category.Description)}</span>
                <span class="cat-badge">{category.Score:F0} 分 · {failed} 项未通过</span>
              </summary>
              <table class="checks"><tbody>
              {rows}
              </tbody></table>
            </details>
            """;
    }

    private static string StatCard(string label, int value, string kind, string? note = null)
    {
        return $"""
            <div class="stat {kind}">
              <b>{value}</b>
              <span>{E(label)}</span>
              {(string.IsNullOrWhiteSpace(note) ? "" : $"<em>{E(note)}</em>")}
            </div>
            """;
    }

    private static string ScoreNote(GateReport report) => report.VerdictCode switch
    {
        "ready" => "未发现阻断项，关键质量维度均达标，可按发布流程部署。",
        "conditional" => $"仍有 {report.Majors} 个重大项待整改，建议完成整改并复检后再上线。",
        _ => $"存在 {report.Blockers} 个阻断项，禁止上线；请优先修复后再执行门禁。"
    };

    private static string StatusText(CheckStatus status) => status switch
    {
        CheckStatus.Passed => "通过",
        CheckStatus.Warning => "警告",
        CheckStatus.Failed => "未通过",
        _ => "跳过"
    };

    private static string SeverityText(Severity severity) => severity switch
    {
        Severity.Blocker => "阻断",
        Severity.Major => "重大",
        Severity.Minor => "一般",
        _ => "提示"
    };

    private static string BuildJson(GateReport report)
    {
        var ctx = report.Context;
        var payload = new
        {
            project = "陈医生诊所处方系统",
            version = ctx.ProjectVersion,
            generatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            durationSeconds = Math.Round((DateTime.Now - ctx.StartedAt).TotalSeconds, 1),
            score = report.Score,
            verdict = report.Verdict,
            verdictCode = report.VerdictCode,
            counts = new
            {
                total = report.TotalChecks,
                passed = report.PassedChecks,
                blockers = report.Blockers,
                majors = report.Majors,
                minors = report.Minors,
                warnings = report.Warnings,
                skipped = report.SkippedChecks
            },
            environment = new
            {
                root = ctx.Root,
                dotnet = ctx.DotnetVersion,
                node = ctx.NodeVersion,
                npm = ctx.NpmVersion,
                commit = ctx.Commit,
                branch = ctx.Branch,
                dirty = ctx.Dirty
            },
            categories = report.Categories.Select(c => new
            {
                c.Id,
                c.Name,
                c.Weight,
                score = c.Score,
                checks = c.Results.Select(r => new
                {
                    r.Id,
                    r.Title,
                    severity = r.Severity.ToString(),
                    status = r.Status.ToString(),
                    r.Standard,
                    r.Message,
                    r.Remediation,
                    r.Metric,
                    r.Threshold,
                    r.Unit,
                    durationSeconds = Math.Round(r.Duration.TotalSeconds, 2),
                    evidence = r.Evidence.Select(e => new { e.File, e.Line, e.Snippet })
                })
            })
        };

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    private static string BuildMarkdown(GateReport report)
    {
        var ctx = report.Context;
        var sb = new StringBuilder();
        sb.AppendLine("# 上线就绪度检测报告 · 陈医生诊所处方系统");
        sb.AppendLine();
        sb.AppendLine($"- 版本：v{ctx.ProjectVersion}");
        sb.AppendLine($"- 提交：{ctx.Commit}{(ctx.Dirty ? "（含未提交改动）" : "")}（{ctx.Branch}）");
        sb.AppendLine($"- 生成时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"- 结论：**{report.Verdict}**，就绪度 **{report.Score:F1}**");
        sb.AppendLine($"- 统计：{report.TotalChecks} 项检查，阻断 {report.Blockers} / 重大 {report.Majors} / 一般 {report.Minors} / 警告 {report.Warnings}");
        sb.AppendLine();
        sb.AppendLine("## 维度得分");
        sb.AppendLine();
        sb.AppendLine("| 维度 | 权重 | 得分 | 未通过 |");
        sb.AppendLine("|------|------|------|--------|");
        foreach (var category in report.Categories)
        {
            sb.AppendLine($"| {category.Name} | {category.Weight} | {category.Score:F0} | {category.Results.Count(r => r.Status == CheckStatus.Failed)} |");
        }
        sb.AppendLine();
        sb.AppendLine("## 阻断与重大项");
        sb.AppendLine();

        var keyFindings = report.All
            .Where(r => r.Status == CheckStatus.Failed && r.Severity >= Severity.Major)
            .ToList();
        if (keyFindings.Count == 0)
        {
            sb.AppendLine("未发现阻断项或重大项。");
        }
        else
        {
            foreach (var item in keyFindings)
            {
                sb.AppendLine($"### [{SeverityText(item.Severity)}] {item.Id} {item.Title}");
                sb.AppendLine();
                sb.AppendLine(item.Message);
                if (!string.IsNullOrWhiteSpace(item.Remediation))
                    sb.AppendLine($"\n**整改建议：** {item.Remediation}");
                if (item.Evidence.Count > 0)
                {
                    sb.AppendLine("\n**证据：**");
                    foreach (var evidence in item.Evidence.Take(8))
                        sb.AppendLine($"- `{evidence.Display}` {evidence.Snippet}");
                }
                sb.AppendLine();
            }
        }

        sb.AppendLine("## 全部检查明细");
        sb.AppendLine();
        foreach (var category in report.Categories)
        {
            sb.AppendLine($"### {category.Name}（{category.Score:F0} 分）");
            sb.AppendLine();
            sb.AppendLine("| 编号 | 检查项 | 状态 | 说明 |");
            sb.AppendLine("|------|--------|------|------|");
            foreach (var item in category.Results)
            {
                var message = item.Message.Replace("|", "\\|");
                sb.AppendLine($"| {item.Id} | {item.Title} | {StatusText(item.Status)} | {message} |");
            }
            sb.AppendLine();
        }

        sb.AppendLine("---");
        sb.AppendLine("> 本报告为工程化门禁结果，不替代渗透测试、性能压测与合规测评。");
        return sb.ToString();
    }

    private static string E(string? text) =>
        System.Net.WebUtility.HtmlEncode(text ?? string.Empty);

    private const string Css = """
        :root {
          --ink: #111827; --muted: #6b7280; --rule: #e5e7eb; --bg: #f8fafc;
          --accent: #0f766e; --danger: #dc2626; --warn: #d97706; --ok: #059669;
        }
        * { box-sizing: border-box; }
        body { margin: 0; background: var(--bg); color: var(--ink);
          font-family: "Microsoft YaHei", "PingFang SC", "Segoe UI", system-ui, sans-serif;
          line-height: 1.65; font-size: 14px; }
        .page { max-width: 1080px; margin: 0 auto; padding: 28px 20px 64px; }
        .hero { background: linear-gradient(135deg, #0f766e 0%, #134e4a 60%, #1e293b 100%);
          color: #fff; border-radius: 16px; padding: 34px 34px 30px; position: relative; overflow: hidden; }
        .hero::after { content: ""; position: absolute; right: -60px; top: -60px; width: 240px; height: 240px;
          border-radius: 50%; background: rgba(255,255,255,.06); }
        .eyebrow { font-size: 12px; letter-spacing: .18em; color: #99f6e4; font-weight: 600; }
        .hero h1 { font-size: 26px; line-height: 1.35; margin: 10px 0 14px; font-weight: 700; }
        .hero h1 span { color: #99f6e4; }
        .meta { display: flex; flex-wrap: wrap; gap: 8px 18px; font-size: 12.5px; color: #cbd5e1; }
        .verdict { display: inline-block; margin-top: 18px; padding: 7px 18px; border-radius: 999px;
          font-weight: 700; font-size: 15px; background: rgba(255,255,255,.14); border: 1px solid rgba(255,255,255,.35); }
        .verdict.ready { background: #059669; border-color: #34d399; }
        .verdict.conditional { background: #b45309; border-color: #fbbf24; }
        .verdict.blocked { background: #b91c1c; border-color: #fca5a5; }
        section { background: #fff; border: 1px solid var(--rule); border-radius: 14px;
          padding: 22px 24px; margin-top: 18px; }
        h2 { font-size: 17px; margin: 0 0 16px; padding-left: 10px; border-left: 4px solid var(--accent); }
        .overview { display: grid; grid-template-columns: 260px 1fr; gap: 22px; }
        .score-card { display: flex; flex-direction: column; align-items: center; justify-content: center;
          background: #f0fdfa; border-radius: 12px; padding: 18px; }
        .ring { width: 132px; height: 132px; border-radius: 50%;
          background: conic-gradient(var(--ring) calc(var(--pct) * 1%), #d1d5db 0);
          display: grid; place-items: center; }
        .ring-inner { width: 104px; height: 104px; border-radius: 50%; background: #fff;
          display: flex; flex-direction: column; align-items: center; justify-content: center; }
        .ring-inner b { font-size: 30px; line-height: 1.1; }
        .ring-inner span { font-size: 11px; color: var(--muted); }
        .score-note { font-size: 12.5px; color: var(--muted); text-align: center; margin: 12px 0 0; }
        .stats { display: grid; grid-template-columns: repeat(2, 1fr); gap: 12px; }
        .stat { border: 1px solid var(--rule); border-radius: 10px; padding: 14px 16px; background: #fafafa; }
        .stat b { display: block; font-size: 26px; line-height: 1.2; }
        .stat span { font-size: 12.5px; color: var(--muted); }
        .stat em { display: block; font-style: normal; font-size: 11.5px; color: var(--muted); margin-top: 2px; }
        .stat.blocker b { color: var(--danger); }
        .stat.major b { color: var(--warn); }
        .stat.minor b { color: #475569; }
        .stat.total b { color: var(--accent); }
        .cats { display: flex; flex-direction: column; gap: 10px; }
        .cat-row { display: grid; grid-template-columns: 240px 1fr 56px; gap: 14px; align-items: center; }
        .cat-name { font-weight: 600; font-size: 13.5px; }
        .cat-name span { display: block; font-weight: 400; font-size: 11.5px; color: var(--muted); }
        .bar { height: 9px; background: #eef2f7; border-radius: 999px; overflow: hidden; }
        .bar i { display: block; height: 100%; border-radius: 999px; }
        .cat-score { text-align: right; font-weight: 700; font-size: 15px; }
        .filters { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 14px; }
        .filters button { border: 1px solid var(--rule); background: #f8fafc; border-radius: 999px;
          padding: 5px 14px; font-size: 12.5px; cursor: pointer; color: #334155; }
        .filters button:hover { border-color: var(--accent); color: var(--accent); }
        .filters button.active { background: var(--accent); border-color: var(--accent); color: #fff; }
        .finding { border: 1px solid var(--rule); border-left: 4px solid var(--warn);
          border-radius: 10px; padding: 14px 16px; margin-bottom: 12px; background: #fffdf8; }
        .finding[data-sev="blocker"] { border-left-color: var(--danger); background: #fff7f7; }
        .finding-head { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
        .finding p { margin: 8px 0 0; font-size: 13px; }
        .finding .fix { color: #065f46; }
        .finding .std { color: var(--muted); font-size: 11.5px; }
        .sev { font-size: 11px; padding: 2px 8px; border-radius: 999px; color: #fff; }
        .sev.blocker { background: var(--danger); } .sev.major { background: var(--warn); }
        .fid { font-family: Consolas, monospace; font-size: 12px; color: var(--muted); }
        details.cat { border: 1px solid var(--rule); border-radius: 10px; margin-bottom: 10px; overflow: hidden; }
        details.cat > summary { cursor: pointer; padding: 13px 16px; background: #f8fafc;
          display: flex; flex-wrap: wrap; gap: 4px 14px; align-items: baseline; }
        .cat-title { font-weight: 700; font-size: 14px; }
        .cat-desc { color: var(--muted); font-size: 12px; flex: 1; }
        .cat-badge { font-size: 12px; color: var(--accent); font-weight: 600; }
        table.checks { width: 100%; border-collapse: collapse; }
        table.checks td { border-top: 1px solid var(--rule); padding: 11px 14px; vertical-align: top; font-size: 12.8px; }
        .cell-id { width: 76px; font-family: Consolas, monospace; color: var(--muted); font-size: 11.5px; }
        .cell-title div { color: #475569; margin-top: 2px; }
        .cell-title .fix { color: #065f46; margin-top: 4px; font-size: 12px; }
        .cell-status { width: 96px; text-align: right; white-space: nowrap; }
        .chip { display: inline-block; padding: 2px 9px; border-radius: 999px; font-size: 11.5px; }
        .chip.pass { background: #dcfce7; color: #166534; }
        .chip.warn { background: #fef3c7; color: #92400e; }
        .chip.fail { background: #fee2e2; color: #991b1b; }
        .chip.skip { background: #e5e7eb; color: #4b5563; }
        .metric { display: block; margin-top: 4px; font-size: 11.5px; color: var(--muted); }
        details.ev { margin-top: 6px; }
        details.ev summary { font-size: 11.5px; color: var(--accent); cursor: pointer; }
        details.ev ul { margin: 6px 0 0; padding-left: 18px; color: #475569; font-size: 11.8px; }
        details.ev code { background: #f1f5f9; padding: 1px 5px; border-radius: 4px; font-size: 11.5px; }
        table.mapping { width: 100%; border-collapse: collapse; font-size: 12.8px; }
        table.mapping th, table.mapping td { border: 1px solid var(--rule); padding: 9px 12px; text-align: left; vertical-align: top; }
        table.mapping th { background: #f8fafc; }
        table.mapping td:first-child { width: 32%; font-weight: 600; color: #0f766e; }
        .notes p { margin: 0 0 10px; font-size: 12.8px; color: #374151; }
        .notes code { background: #f1f5f9; padding: 1px 5px; border-radius: 4px; }
        .empty { color: var(--muted); font-size: 13px; }
        footer { text-align: center; color: var(--muted); font-size: 11.5px; margin-top: 26px; }
        @media (max-width: 760px) {
          .overview { grid-template-columns: 1fr; }
          .cat-row { grid-template-columns: 1fr 60px; }
          .cat-row .bar { grid-column: 1 / -1; }
          .meta { font-size: 11.5px; }
        }
        @media print {
          body { background: #fff; } section { break-inside: avoid; box-shadow: none; }
          .filters { display: none; }
        }
        """;

    private const string Js = """
        document.querySelectorAll('[data-filter]').forEach(function (btn) {
          btn.addEventListener('click', function () {
            document.querySelectorAll('[data-filter]').forEach(function (b) { b.classList.remove('active'); });
            btn.classList.add('active');
            var filter = btn.getAttribute('data-filter');
            document.querySelectorAll('.finding').forEach(function (el) {
              el.style.display = (filter === 'all' || el.getAttribute('data-sev') === filter) ? '' : 'none';
            });
            document.querySelectorAll('tr.row').forEach(function (el) {
              el.style.display = (filter === 'all' || el.getAttribute('data-sev') === filter) ? '' : 'none';
            });
          });
        });
        function setAll(open) {
          document.querySelectorAll('details.cat, details.ev').forEach(function (d) { d.open = open; });
        }
        """;
}
