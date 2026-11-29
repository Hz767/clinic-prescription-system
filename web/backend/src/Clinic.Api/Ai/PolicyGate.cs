namespace Clinic.Api.Ai;

/// <summary>
/// 内容合规 + 剂量安全护栏。AI 输出是"建议"，最终写库仍由内核业务校验决定；
/// 此处对 AI 产物做轻量硬度过滤（超长/空/明显危险词），仅用于提升建议质量，不替代业务校验。
/// </summary>
public interface IPolicyGate
{
    /// <summary>校验一段 AI 生成的建议文本是否可安全展示。</summary>
    PolicyVerification VerifyText(string action, string? text);

    /// <summary>对 AI 处方候选做剂量合理性提示（不阻断入库，仅提示）。</summary>
    IReadOnlyList<string> CheckDoseCaution(string drugName, decimal? dose, string? doseUnit);
}

public sealed record PolicyVerification(bool Allowed, string? Reason);

/// <summary>
/// 默认护栏实现。规则简单、可扩展：空/超长输出判为不可用；危险指令关键词不信任。
/// </summary>
public sealed class DefaultPolicyGate : IPolicyGate
{
    private static readonly string[] BlockedKeywords = { "自杀", "过量注射", "非法" };

    public PolicyVerification VerifyText(string action, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new PolicyVerification(false, "AI 未返回可用内容");
        if (text.Length > 6000)
            return new PolicyVerification(false, "AI 输出过长，已截断为人工提示");

        foreach (var kw in BlockedKeywords)
        {
            if (text.Contains(kw, StringComparison.OrdinalIgnoreCase))
                return new PolicyVerification(false, "输出包含需人工复核的敏感内容");
        }
        return new PolicyVerification(true, null);
    }

    public IReadOnlyList<string> CheckDoseCaution(string drugName, decimal? dose, string? doseUnit)
    {
        var cautions = new List<string>();
        if (dose.HasValue && dose.Value > 5000)
            cautions.Add($"「{drugName}」单次剂量 {dose}{doseUnit} 偏高，请人工复核");
        return cautions;
    }
}