using Clinic.Api.Ai;
using Clinic.Application.Interfaces;
using Clinic.Shared.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Clinic.Api.Controllers;

/// <summary>
/// AI 辅助 API。定位：
/// 1) 复用内核确定性 7 项规则预审（纯 C#，不依赖 LLM）；
/// 2) DeepSeek Harness 编排（信息抽取/病历/处方建议/答疑）。
/// 安全护栏：所有 LLM 输出仅是"建议"，不触碰任何写库；处方最终写入仍走内核校验。
/// 未配置 DeepSeek Key 时自动降级为离线模拟（AI 前置可用，仅无真实结果）。
/// </summary>
[ApiController]
[Authorize]
[EnableRateLimiting("ai")]
[Route("api/ai")]
public sealed class AiController : ControllerBase
{
    private readonly IPrescriptionService _prescriptions;
    private readonly AiHarness _harness;
    private readonly IUserSession _session;

    public AiController(IPrescriptionService prescriptions, AiHarness harness, IUserSession session)
    {
        _prescriptions = prescriptions;
        _harness = harness;
        _session = session;
    }

    /// <summary>AI 能力与后端状态（含当前网关是否在线）。</summary>
    [HttpGet("status")]
    public IActionResult Status()
        => Ok(new
        {
            configured = _harness.IsConfigured,
            provider = _harness.ProviderName,
            rulesEnabled = true,
            message = _harness.IsConfigured ? "DeepSeek 在线可用" : "未配置 DeepSeek Key，当前为离线模拟（仅演示链路，无真实 AI 结果）",
        });

    /// <summary>复用内核确定性 7 项规则预审（纯 C#，不依赖 LLM，零风险）。</summary>
    [HttpGet("{id:long}/precheck")]
    public async Task<IActionResult> Precheck(long id, CancellationToken ct)
    {
        try
        {
            var report = await _prescriptions.GetAiReviewSuggestionsAsync(id, ct);
            return Ok(new { report, hasBlockers = report.Contains("【严重】", StringComparison.Ordinal) });
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }

    /// <summary>步骤1：从自由文本抽取结构化问诊要素。</summary>
    [HttpPost("extract")]
    public async Task<IActionResult> Extract([FromBody] ExtractRequest req, CancellationToken ct)
    {
        var (result, error) = await _harness.ExtractSessionAsync(
            OperatorId, new ExtractSessionInput(req.ChiefComplaint, req.Diagnosis, req.VitalSigns, req.History), ct);
        return result is not null ? Ok(result) : Degraded(error);
    }

    /// <summary>步骤3：AI 生成结构化门诊病历草稿。</summary>
    [HttpPost("record")]
    public async Task<IActionResult> Record([FromBody] ExtractRequest req, CancellationToken ct)
    {
        var (draft, error) = await _harness.GenerateRecordAsync(
            OperatorId, new ExtractSessionInput(req.ChiefComplaint, req.Diagnosis, req.VitalSigns, req.History), ct);
        return draft is not null ? Ok(draft) : Degraded(error);
    }

    /// <summary>步骤4：AI 处方建议（仅建议，不入库）。</summary>
    [HttpPost("prescription")]
    public async Task<IActionResult> Prescription([FromBody] RxRequest req, CancellationToken ct)
    {
        var (advice, error) = await _harness.SuggestPrescriptionAsync(OperatorId, req.Diagnosis, ct);
        return advice is not null ? Ok(advice) : Degraded(error);
    }

    /// <summary>步骤5：AI 医患答疑。</summary>
    [HttpPost("ask")]
    public async Task<IActionResult> Ask([FromBody] AskRequest req, CancellationToken ct)
    {
        var (answer, error) = await _harness.AskAsync(OperatorId, req.Context ?? "", req.Question ?? "", ct);
        return answer is not null ? Ok(answer) : Degraded(error);
    }

    private long OperatorId => _session.UserId ?? throw new UnauthorizedAccessException("未登录或登录已过期");

    private IActionResult Degraded(string? error)
        => Ok(new { degraded = true, message = error ?? "AI 暂不可用，已降级为仅人工处理" });

    public sealed record ExtractRequest(string? ChiefComplaint, string? Diagnosis, string? VitalSigns, string? History);
    public sealed record RxRequest(string? Diagnosis);
    public sealed record AskRequest(string? Context, string? Question);
}