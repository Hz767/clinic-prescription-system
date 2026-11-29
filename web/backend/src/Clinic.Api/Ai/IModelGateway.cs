using System.Text.Json;
using System.Text.Json.Nodes;

namespace Clinic.Api.Ai;

/// <summary>聊天消息的一条角色消息。</summary>
public sealed record ChatMessage(string Role, string Content);

/// <summary>模型网关的统一请求体。</summary>
public sealed class ChatRequest
{
    public string? Model { get; init; }
    public required IReadOnlyList<ChatMessage> Messages { get; init; }
    public double Temperature { get; init; } = 0.3;
    public int MaxTokens { get; init; } = 4096;
    /// <summary>附加的 JSON Schema（System Prompt 末尾将被拼接 JSON 输出约束）。</summary>
    public string? JsonSchema { get; init; }
    public int? JsonMaxRetries { get; init; }
}

/// <summary>模型网关的统一响应体。</summary>
public sealed record ChatResponse(
    bool IsAvailable,
    string Content,
    string? Model,
    string? ErrorMessage)
{
    /// <summary>LLM 不可用（未配 Key/超时/限流）时置 True，调用方据此降级为"仅人工"。</summary>
    public bool Degraded => !IsAvailable || string.IsNullOrWhiteSpace(Content);
}

/// <summary>
/// 统一的模型调用端口（DeepSeek 在线 / Mock 离线 / 未来可换其他）。
/// 设计原点：把 LLM 从"单点工具"升级为"可回退、可观测"的编排底层。
/// 网关层只负责"调用模型并拿到文本"，业务结构与护栏由 AiHarness 负责。
/// </summary>
public interface IModelGateway
{
    /// <summary>当前是否配置了可用的模型后端（在线 Key / Mock 模式）。</summary>
    bool IsConfigured { get; }

    /// <summary>模型显示名（如 "deepseek-chat" / "离线模拟"），用于 UI 展示。</summary>
    string ProviderName { get; }

    /// <summary>执行一次聊天补全，返回原始文本。</summary>
    Task<ChatResponse> ChatAsync(ChatRequest req, CancellationToken ct = default);

    /// <summary>
    /// 强制模型输出符合 <paramref name="jsonSchema"/> 的 JSON 对象。
    /// 失败的畸形输出会自动重试 <paramref name="jsonSchema"/> 次数（指数退避）。
    /// </summary>
    Task<(string? Json, string? Error)> StructuredGenerateAsync(
        string system, string user, string jsonSchema, int maxRetries = 2, CancellationToken ct = default);
}