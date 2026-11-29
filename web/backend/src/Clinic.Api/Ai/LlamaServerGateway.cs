using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Clinic.Api.Ai;

/// <summary>
/// 本地 llama.cpp 服务器网关（OpenAI 兼容 /v1/chat/completions）。
/// 用于离线/内网场景：宿主进程通过 <c>llama-server</c> 在前置端口（默认 127.0.0.1:8080）
/// 提供模型（如 Bonsai 8B）。本网关把 DeepSeek 优先策略降级为"本地模型优先"，
/// 仅当未配置 DeepSeek Key 时选用；连不上时返回 Degraded，由上层降级为"仅人工"。
/// 注意：本地小模型思维链可能返回冗余文本，这里对 Bonsai/qwen 风格的回答做轻量清理。
/// </summary>
public sealed class LlamaServerGateway : IModelGateway
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly string _model;

    public LlamaServerGateway(string baseUrl, string model)
    {
        _baseUrl = (string.IsNullOrWhiteSpace(baseUrl) ? "http://127.0.0.1:8080" : baseUrl).TrimEnd('/');
        _model = string.IsNullOrWhiteSpace(model) ? "bonsai" : model;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
    }

    public bool IsConfigured => true;
    public string ProviderName => $"本地模型({_model}@{_baseUrl})";

    public async Task<ChatResponse> ChatAsync(ChatRequest req, CancellationToken ct = default)
    {
        try
        {
            var url = $"{_baseUrl}/v1/chat/completions";
            using var httpReq = new HttpRequestMessage(HttpMethod.Post, url);

            var payload = new JsonObject
            {
                ["model"] = req.Model ?? _model,
                ["messages"] = new JsonArray(req.Messages
                    .Select(m => new JsonObject { ["role"] = m.Role, ["content"] = m.Content })
                    .ToArray<JsonNode>()),
                ["temperature"] = req.Temperature,
                ["max_tokens"] = req.MaxTokens,
                ["stream"] = false,
            };
            httpReq.Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");

            using var resp = await _http.SendAsync(httpReq, HttpCompletionOption.ResponseContentRead, ct);

            if (!resp.IsSuccessStatusCode)
            {
                var errBody = await resp.Content.ReadAsStringAsync(ct);
                return new ChatResponse(false, string.Empty, _model, $"本地模型 {_baseUrl} 返回 {(int)resp.StatusCode}: {Truncate(errBody, 200)}");
            }

            using var body = JsonDocument.Parse(await resp.Content.ReadAsStreamAsync(ct));
            var root = body.RootElement;
            var content = root.TryGetProperty("choices", out var choices)
                          && choices.GetArrayLength() > 0
                          && choices[0].TryGetProperty("message", out var message)
                          && message.TryGetProperty("content", out var contentProp)
                ? contentProp.GetString()
                : null;

            var model = root.TryGetProperty("model", out var mRet) ? mRet.GetString() : _model;
            return string.IsNullOrWhiteSpace(content)
                ? new ChatResponse(false, string.Empty, model, "本地模型响应缺少 choices[0].message.content")
                : new ChatResponse(true, CleanupAssistantContent(content), model, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ChatResponse(false, string.Empty, _model, $"调用本地模型失败: {ex.Message}（请确认 llama-server 已在该端口运行）");
        }
    }

    public async Task<(string? Json, string? Error)> StructuredGenerateAsync(
        string system, string user, string jsonSchema, int maxRetries = 2, CancellationToken ct = default)
    {
        var attempt = 0;
        while (true)
        {
            if (attempt > 0 && ct.IsCancellationRequested)
                return (null, "已取消");

            var sys = new StringBuilder(system);
            if (!string.IsNullOrWhiteSpace(jsonSchema))
                sys.AppendLine().AppendLine("你必须只输出一个符合以下 JSON Schema 的 JSON 对象，不要输出任何解释、markdown 或额外内容：").AppendLine(jsonSchema);

            var resp = await ChatAsync(new ChatRequest
            {
                Messages = new[]
                {
                    new ChatMessage("system", sys.ToString()),
                    new ChatMessage("user", user),
                },
                Temperature = 0.2,
                MaxTokens = 2048,
            }, ct);

            if (resp.Degraded)
                return (null, resp.ErrorMessage ?? "模型不可用");

            var json = ExtractJson(resp.Content);
            if (json is not null && IsJsonObject(json))
                return (json, null);

            if (attempt >= maxRetries)
                return (null, $"模型多次返回非 JSON 结果，已降级为人工处理。原始输出: {Truncate(resp.Content, 300)}");

            attempt++;
            await Task.Delay(TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt)), ct).ConfigureAwait(false);
        }
    }

    /// <summary>清理 Bonsai/qwen 思维链残留（"-&gt;\nresponse\n\n" 分隔，取回答段）。</summary>
    private static string CleanupAssistantContent(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return content;

        var marker = "\n response\n\n";
        var idx = content.IndexOf(marker, StringComparison.Ordinal);
        if (idx >= 0)
            return content[(idx + marker.Length)..].TrimStart();

        if (content.TrimStart().StartsWith("thinking", StringComparison.OrdinalIgnoreCase))
        {
            var rIdx = content.IndexOf("response\n", StringComparison.OrdinalIgnoreCase);
            if (rIdx >= 0)
                return content[(rIdx + "response\n".Length)..].TrimStart();
        }

        return content.Trim();
    }

    private static string? ExtractJson(string text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        var start = text.IndexOf('{');
        if (start < 0)
            return null;
        var depth = 0;
        var inString = false;
        for (var i = start; i < text.Length; i++)
        {
            var ch = text[i];
            if (inString)
            {
                if (ch == '\\') { i++; continue; }
                if (ch == '"') inString = false;
                continue;
            }
            if (ch == '"') { inString = true; continue; }
            if (ch == '{') depth++;
            else if (ch == '}')
            {
                depth--;
                if (depth == 0)
                    return text.Substring(start, i - start + 1);
            }
        }
        return null;
    }

    private static bool IsJsonObject(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch
        {
            return false;
        }
    }

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}