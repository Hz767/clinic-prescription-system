namespace Clinic.Api.Ai;

/// <summary>
/// 离线 Mock 网关：未配置 DeepSeek Key 时启用，返回确定性的模拟 JSON，
/// 用于开发与演示（不需要真实 Key 也能跑通 UI 编排链路）。
/// 一旦配置了 DeepSeek Key（在线优先），此网关便不再被选用。
/// </summary>
public sealed class MockGateway : IModelGateway
{
    public bool IsConfigured => true;
    public string ProviderName => "离线模拟（未配置 DeepSeek Key）";

    public Task<ChatResponse> ChatAsync(ChatRequest req, CancellationToken ct = default)
    {
        var lastUser = req.Messages.LastOrDefault(m => m.Role == "user")?.Content ?? string.Empty;
        var content =
            $"【离线模拟响应】\n收到你的输入：{Trim(lastUser, 120)}\n\n" +
            "此为占位输出。配置 DeepSeek API Key 后将输出真实 AI 分析。";
        return Task.FromResult(new ChatResponse(true, content, "mock", null));
    }

    public Task<(string? Json, string? Error)> StructuredGenerateAsync(
        string system, string user, string jsonSchema, int maxRetries = 2, CancellationToken ct = default)
    {
        // 返回符合 schema 的确定性空骨架，让前端能渲染结构而不崩。
        var json = "{\"summary\":\"\",\"items\":[],\"suggestions\":[],\"advice\":\"\",\"conclusion\":\"\",\"recommendation\":\"\"}";
        return Task.FromResult<(string?, string?)>((json, null));
    }

    private static string Trim(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}