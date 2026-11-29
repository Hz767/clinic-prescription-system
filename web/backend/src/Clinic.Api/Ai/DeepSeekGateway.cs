using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Clinic.Api.Ai;

/// <summary>
/// DeepSeek 官方 API 在线网关（OpenAI 兼容 /chat/completions）。
/// API Key 通过 secrets/deepseek.key 或环境变量 DeepSeek__ApiKey 注入，绝不硬编码。
/// 未配置 Key 时 IsConfigured=false，对外呈现"未启用在线 AI"。
/// </summary>
public sealed class DeepSeekGateway : IModelGateway
{
    private readonly HttpClient _http;
    private readonly string? _apiKey;
    private readonly string _endpoint;
    private readonly string _model;

    public DeepSeekGateway(string? apiKey, string endpoint, string model)
    {
        _apiKey = apiKey;
        _endpoint = string.IsNullOrWhiteSpace(endpoint) ? "https://api.deepseek.com" : endpoint;
        _model = string.IsNullOrWhiteSpace(model) ? "deepseek-chat" : model;

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_apiKey);
    public string ProviderName => IsConfigured ? _model : "未配置在线 AI";

    public async Task<ChatResponse> ChatAsync(ChatRequest req, CancellationToken ct = default)
    {
        if (!IsConfigured)
            return new ChatResponse(false, string.Empty, null, "DeepSeek API Key 未配置。请在 secrets/deepseek.key 或环境变量 DeepSeek__ApiKey 中配置。");

        try
        {
            var url = $"{_endpoint.TrimEnd('/')}/chat/completions";
            using var httpReq = new HttpRequestMessage(HttpMethod.Post, url);
            httpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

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
                var msg = $"DeepSeek 返回 {(int)resp.StatusCode} {(resp.StatusCode)}: {Truncate(errBody, 200)}";
                return new ChatResponse(false, string.Empty, null, msg);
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
                ? new ChatResponse(false, string.Empty, model, "DeepSeek 响应缺少 choices[0].message.content")
                : new ChatResponse(true, content.Trim(), model, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ChatResponse(false, string.Empty, null, $"调用 DeepSeek 失败: {ex.Message}");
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

    /// <summary>从模型输出中提取第一个完整的 JSON 对象（花括号深度匹配）。</summary>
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