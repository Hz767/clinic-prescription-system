using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Clinic.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Api.Services;

/// <summary>
/// 医生个性化偏好的数据库存取（Web 多人环境按当前登录用户隔离）。
/// 对应 WPF 端本地 JSON 的 PrescriptionTemplateStore + DoctorPreferencesStore，
/// Web 改为以 JSON 文档存储于 doctor_preferences 表，不入业务事务。
/// 通过 DbContext 已配置的连接执行 ADO 读写，避免额外引入 Npgsql 直接依赖。
/// </summary>
public class DoctorPreferenceStore
{
    private readonly ClinicDbContext _db;

    public DoctorPreferenceStore(ClinicDbContext db)
    {
        _db = db;
    }

    public async Task<string> GetAsync(long userId, CancellationToken ct = default)
    {
        var json = await ScalarAsync("SELECT preferences_json FROM doctor_preferences WHERE user_id=@u",
            new[] { ("@u", (object)userId) }, ct) as string;
        return string.IsNullOrEmpty(json) ? DefaultJson : json;
    }

    public async Task SaveAsync(long userId, string json, CancellationToken ct = default)
    {
        await ExecuteAsync("""
            INSERT INTO doctor_preferences(user_id, preferences_json, updated_at)
            VALUES(@u, @j, now())
            ON CONFLICT(user_id) DO UPDATE SET preferences_json=EXCLUDED.preferences_json, updated_at=now()
            """, new[] { ("@u", (object)userId), ("@j", (object)json) }, ct);
    }

    /// <summary>默认偏好文档：与前端结构保持一致的初始形态</summary>
    public const string DefaultJson =
        """{"commonChiefComplaints":[],"commonDiagnoses":[],"drugPackages":[],"templates":[],"defaults":{"defaultFrequency":"每日三次","defaultRoute":"口服","defaultDose":1,"defaultDoseUnit":"片","defaultDurationDays":3,"defaultQty":9}}""";

    private async Task<object?> ScalarAsync(string sql, (string, object)[] prms, CancellationToken ct)
    {
        var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        AddParams(cmd, prms);
        return await cmd.ExecuteScalarAsync(ct);
    }

    private async Task ExecuteAsync(string sql, (string, object)[] prms, CancellationToken ct)
    {
        var conn = await OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        AddParams(cmd, prms);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static void AddParams(DbCommand cmd, (string, object)[] prms)
    {
        foreach (var (name, value) in prms)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = name;
            p.Value = value ?? DBNull.Value;
            cmd.Parameters.Add(p);
        }
    }

    private async Task<System.Data.Common.DbConnection> OpenConnectionAsync(CancellationToken ct)
    {
        var conn = _db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
            await conn.OpenAsync(ct);
        return conn;
    }
}