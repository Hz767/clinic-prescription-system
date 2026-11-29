using Clinic.Application.DTOs;
using Clinic.Application.Interfaces;
using Clinic.Domain.Interfaces;

namespace Clinic.UnitTests.Support;

/// <summary>PDF 服务替身：不真正渲染文件，只返回路径并记录最后一次调用数据。</summary>
public sealed class FakePdfService : IPdfService
{
    public PrescriptionPdfData? LastData { get; private set; }
    public string? LastOutputPath { get; private set; }
    public int CallCount { get; private set; }

    public string GeneratePrescriptionPdf(PrescriptionPdfData data, string outputPath)
    {
        CallCount++;
        LastData = data;
        LastOutputPath = outputPath;
        return outputPath + ".pdf";
    }
}

/// <summary>加密服务替身：使用可逆前缀，便于断言解密结果。</summary>
public sealed class FakeEncryptionService : IEncryptionService
{
    private const string Prefix = "enc:";

    public string Encrypt(string plaintext) => Prefix + plaintext;

    public string Decrypt(string ciphertext) =>
        ciphertext.StartsWith(Prefix, StringComparison.Ordinal)
            ? ciphertext[Prefix.Length..]
            : ciphertext;

    public string HashPhone(string phone) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(phone))).ToLowerInvariant();
}

/// <summary>口令哈希替身：格式为 "hash:{password}"，便于构造登录场景。</summary>
public sealed class FakePasswordHasher : IPasswordHasher
{
    public string Hash(string password) => "hash:" + password;

    public bool Verify(string password, string hash) =>
        string.Equals(hash, "hash:" + password, StringComparison.Ordinal);
}

/// <summary>审计服务替身：适用于不关心哈希链细节的服务测试。</summary>
public sealed class RecordingAuditService : IAuditService
{
    public List<(string Action, string? Target, string? Payload)> Entries { get; } = new();
    public bool ThrowOnLog { get; set; }

    public Task LogAsync(string action, string? target, string? payload = null, CancellationToken ct = default)
    {
        if (ThrowOnLog) throw new InvalidOperationException("审计服务不可用");
        Entries.Add((action, target, payload));
        return Task.CompletedTask;
    }

    public Task LogSystemAsync(string action, string? target, string? note, string? payloadJson = null, CancellationToken ct = default)
    {
        Entries.Add((action, target, note));
        return Task.CompletedTask;
    }

    public Task<HashChainVerificationResult> VerifyChainAsync(CancellationToken ct = default) =>
        Task.FromResult(new HashChainVerificationResult(true, Entries.Count, Entries.Count, null, null));
}
