using Clinic.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Data.Common;

namespace Clinic.Api.Ai;

/// <summary>
/// AI 调用留痕存储（审计留痕，不参与业务事务）。
/// 记录每次 AI 编排的输入输出，便于排查与合规。
/// </summary>
public interface IReplayStore
{
    Task RecordAsync(string traceId, long userId, string action, string? request, string? response, string? error, CancellationToken ct = default);
}

/// <summary>
/// 基于 PostgreSQL ai_replay 表的留痕实现（幂等建表）。
/// </summary>
public sealed class PostgresReplayStore : IReplayStore
{
    private readonly ClinicDbContext _db;
    private readonly ILogger<PostgresReplayStore> _logger;

    public PostgresReplayStore(ClinicDbContext db, ILogger<PostgresReplayStore> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task RecordAsync(string traceId, long userId, string action, string? request, string? response, string? error, CancellationToken ct = default)
    {
        try
        {
            var conn = await OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO ai_replay(trace_id, user_id, action, request_payload, response_payload, error, created_at)
                VALUES(@t, @u::bigint, @a, @req, @resp, @err, now())
                """;
            AddParam(cmd, "@t", traceId); AddParam(cmd, "@u", userId.ToString()); AddParam(cmd, "@a", action);
            AddParam(cmd, "@req", KeepClaimed(request)); AddParam(cmd, "@resp", KeepClaimed(response));
            AddParam(cmd, "@err", Truncate(error, 1000));
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (Exception ex)
        {
            // 留痕写失败不影响主流程，仅记录日志便于排查。
            _logger.LogWarning(ex, "AI 调用留痕写入 ai_replay 失败, trace={TraceId}, action={Action}", traceId, action);
        }
    }

    public static async Task EnsureTableAsync(ClinicDbContext db, CancellationToken ct = default)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
            await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS ai_replay (
                id BIGSERIAL PRIMARY KEY,
                trace_id TEXT NOT NULL,
                user_id BIGINT NOT NULL,
                action TEXT NOT NULL,
                request_payload TEXT,
                response_payload TEXT,
                error TEXT,
                created_at TIMESTAMPTZ NOT NULL DEFAULT now()
            );
            """;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static string? KeepClaimed(string? s) => Truncate(s, 4000);
    private static string? Truncate(string? s, int n) => string.IsNullOrEmpty(s) ? null : (s.Length <= n ? s : s[..n] + "…");

    private async Task<DbConnection> OpenAsync(CancellationToken ct)
    {
        var conn = _db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
            await conn.OpenAsync(ct);
        return conn;
    }

    private static void AddParam(DbCommand cmd, string name, string? value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = (object?)value ?? DBNull.Value;
        cmd.Parameters.Add(p);
    }
}