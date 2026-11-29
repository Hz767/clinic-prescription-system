using System.Text.Json;
using System.Text.Json.Nodes;

namespace Clinic.Api.Ai;

/// <summary>AI 会话信息抽取输入（来自前端已录入的主诉/体征/历史）。</summary>
public sealed record ExtractSessionInput(
    string? ChiefComplaint,
    string? Diagnosis,
    string? VitalSigns,
    string? History);

/// <summary>AI 会话信息抽取结果。</summary>
public sealed record ExtractSessionResult(
    string? ChiefComplaint,
    string? SuspectedDiagnosis,
    IReadOnlyList<string> KeyFindings,
    IReadOnlyList<string> SuggestedExams,
    string Raw);

/// <summary>AI 病历草稿。</summary>
public sealed record MedicalRecordDraft(
    string? ChiefComplaint,
    string? History,
    string? Exam,
    string? Diagnosis,
    string? Plan,
    string Raw);

/// <summary>AI 处方候选（仅建议，不入库）。</summary>
public sealed record PrescriptionCandidate(
    string DrugName,
    decimal? Dose,
    string? DoseUnit,
    string? Frequency,
    string? Route,
    int? DurationDays,
    string? Note);

/// <summary>AI 处方建议。</summary>
public sealed record PrescriptionAdvice(
    IReadOnlyList<PrescriptionCandidate> Candidates,
    IReadOnlyList<string> Cautions,
    string Raw);

/// <summary>AI 答疑结果。</summary>
public sealed record QaAnswer(
    string Conclusion,
    IReadOnlyList<string> Citations,
    string Raw);

/// <summary>
/// DeepSeek AI Harness 编排器。
/// 负责任务组装、结构化输出的稳定性（重试/降级）、护栏、留痕。
/// AI 全程只产建议，不触碰任何写库。
/// </summary>
public sealed class AiHarness
{
    private readonly IModelGateway _gateway;
    private readonly IPolicyGate _policy;
    private readonly IReplayStore? _replay;

    public AiHarness(IModelGateway gateway, IPolicyGate policy, IReplayStore? replay = null)
    {
        _gateway = gateway;
        _policy = policy;
        _replay = replay;
    }

    public bool IsConfigured => _gateway.IsConfigured;
    public string ProviderName => _gateway.ProviderName;

    private async Task<(string? Json, string? Error)> RunStructuredAsync(
        long userId, string action, string system, string user, string schema, CancellationToken ct)
    {
        var (json, error) = await _gateway.StructuredGenerateAsync(system, user, schema, maxRetries: 2, ct);
        var traceId = $"AI-{Guid.NewGuid():N}";
        if (_replay is not null)
            await _replay.RecordAsync(traceId, userId, action, user, json, error, ct).ConfigureAwait(false);
        return (json, error);
    }

    /// <summary>步骤1：会话信息抽取。</summary>
    public async Task<(ExtractSessionResult? Result, string? Error)> ExtractSessionAsync(
        long userId, ExtractSessionInput input, CancellationToken ct = default)
    {
        var (json, error) = await RunStructuredAsync(userId, "extract", ExtractSystem, ExtractUser(input), ExtractSchema, ct);
        if (json is null)
            return (null, error ?? "AI 不可用");

        var root = JsonNode.Parse(json) as JsonObject;
        return (new ExtractSessionResult(
            Str(root, "chiefComplaint"),
            Str(root, "suspectedDiagnosis"),
            Arr(root, "keyFindings"),
            Arr(root, "suggestedExams"),
            json), null);
    }

    /// <summary>步骤3：病历生成。</summary>
    public async Task<(MedicalRecordDraft? Draft, string? Error)> GenerateRecordAsync(
        long userId, ExtractSessionInput input, CancellationToken ct = default)
    {
        var (json, error) = await RunStructuredAsync(userId, "record", RecordSystem, RecordUser(input), RecordSchema, ct);
        if (json is null)
            return (null, error ?? "AI 不可用");

        var root = JsonNode.Parse(json) as JsonObject;
        return (new MedicalRecordDraft(
            Str(root, "chiefComplaint"),
            Str(root, "history"),
            Str(root, "exam"),
            Str(root, "diagnosis"),
            Str(root, "plan"),
            json), null);
    }

    /// <summary>步骤4：处方建议（仅建议，不入库）。</summary>
    public async Task<(PrescriptionAdvice? Advice, string? Error)> SuggestPrescriptionAsync(
        long userId, string? diagnosis, CancellationToken ct = default)
    {
        var (json, error) = await RunStructuredAsync(userId, "rx_suggest", RxSystem, RxUser(diagnosis ?? ""), RxSchema, ct);
        if (json is null)
            return (null, error ?? "AI 不可用");

        var root = JsonNode.Parse(json) as JsonObject;
        var cands = new List<PrescriptionCandidate>();
        if (root?["candidates"] is JsonArray jarr)
        {
            foreach (var node in jarr)
            {
                if (node is not JsonObject it) continue;
                cands.Add(new PrescriptionCandidate(
                    Str(it, "drugName") ?? "",
                    Dec(it, "dose"),
                    Str(it, "doseUnit"),
                    Str(it, "frequency"),
                    Str(it, "route"),
                    Int(it, "durationDays"),
                    Str(it, "note")));
            }
        }

        return (new PrescriptionAdvice(cands, Arr(root, "cautions"), json), null);
    }

    /// <summary>步骤5：医患答疑（简化版：直接问答 + 提示人工复核）。</summary>
    public async Task<(QaAnswer? Answer, string? Error)> AskAsync(
        long userId, string context, string question, CancellationToken ct = default)
    {
        var (json, error) = await RunStructuredAsync(userId, "qa", QaSystem, QaUser(context, question), QaSchema, ct);
        if (json is null)
            return (null, error ?? "AI 不可用");

        var root = JsonNode.Parse(json) as JsonObject;
        var verdict = _policy.VerifyText("qa", Str(root, "conclusion"));
        return (new QaAnswer(
            Str(root, "conclusion") ?? "（AI 无可信结论，请人工复核）",
            Arr(root, "citations"),
            json), verdict.Allowed ? null : verdict.Reason);
    }

    // ── JSON 读取辅助 ──
    private static string? Str(JsonObject? o, string key) =>
        o?[key]?.GetValue<string>() is { } v ? v : null;

    private static decimal? Dec(JsonObject? o, string key)
    {
        if (o?[key] is not JsonValue v) return null;
        return v.TryGetValue<decimal>(out var d) ? d : null;
    }

    private static int? Int(JsonObject? o, string key)
    {
        if (o?[key] is not JsonValue v) return null;
        return v.TryGetValue<int>(out var i) ? i : null;
    }

    private static IReadOnlyList<string> Arr(JsonObject? o, string key)
    {
        var list = new List<string>();
        if (o?[key] is JsonArray jarr)
            foreach (var n in jarr)
                if (n is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
                    list.Add(s);
        return list;
    }

    // ── Prompts ──
    private const string ExtractSystem =
        "你是诊所的AI问诊信息抽取助手。从医生的自由文本中抽取结构化要素，只输出JSON，不添加解释。";
    private static string ExtractUser(ExtractSessionInput i) =>
        $"主诉：{i.ChiefComplaint}\n初步诊断：{i.Diagnosis}\n体征：{i.VitalSigns}\n病史：{i.History}";
    private const string ExtractSchema = """
        {"type":"object","properties":{
          "chiefComplaint":{"type":"string"},
          "suspectedDiagnosis":{"type":"string"},
          "keyFindings":{"type":"array","items":{"type":"string"}},
          "suggestedExams":{"type":"array","items":{"type":"string"}}
        }}
        """;

    private const string RecordSystem =
        "你是诊所的AI门诊病历生成助手。根据输入生成结构化门诊病历草稿，医生可直接修改。只输出JSON。";
    private static string RecordUser(ExtractSessionInput i) =>
        $"主诉：{i.ChiefComplaint}\n初步诊断：{i.Diagnosis}\n体征：{i.VitalSigns}\n既往史：{i.History}";
    private const string RecordSchema = """
        {"type":"object","properties":{
          "chiefComplaint":{"type":"string"},
          "history":{"type":"string"},
          "exam":{"type":"string"},
          "diagnosis":{"type":"string"},
          "plan":{"type":"string"}
        }}
        """;

    private const string RxSystem =
        "你是诊所的AI处方建议助手。基于诊断给出候选用药（药品名/剂量/频次/途径/疗程）与注意事项。仅建议，不替代医生决策。只输出JSON。";
    private static string RxUser(string diagnosis) => $"诊断：{diagnosis}";
    private const string RxSchema = """
        {"type":"object","properties":{
          "candidates":{"type":"array","items":{"type":"object","properties":{
            "drugName":{"type":"string"},"dose":{"type":"number"},"doseUnit":{"type":"string"},
            "frequency":{"type":"string"},"route":{"type":"string"},"durationDays":{"type":"integer"},
            "note":{"type":"string"}}}},
          "cautions":{"type":"array","items":{"type":"string"}}
        }}
        """;

    private const string QaSystem =
        "你是诊所的AI医患答疑助手。基于诊疗上下文回答患者问题，给出通俗结论与建议引证。若信息不足，明确说明并建议咨询医生。只输出JSON。";
    private static string QaUser(string context, string question) => $"诊疗上下文：{context}\n患者问题：{question}";
    private const string QaSchema = """
        {"type":"object","properties":{
          "conclusion":{"type":"string"},
          "citations":{"type":"array","items":{"type":"string"}}
        }}
        """;
}