using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Clinic.Infrastructure.Data;

/// <summary>
/// 数据库结构初始化器：以 EF Core 迁移建立/升级结构，替代 EnsureCreated。
/// <list type="bullet">
/// <item>空库：执行全部迁移建表，结构变更可版本化审计与回滚；</item>
/// <item>存量库（EnsureCreated 建表、无迁移历史）：先写入 InitialCreate 基线，再增量执行后续迁移。</item>
/// </list>
/// </summary>
public static class DatabaseInitializer
{
    /// <summary>确保数据库结构为最新版本。</summary>
    public static async Task InitializeAsync(ClinicDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.GetMigrations().Any())
        {
            // 尚未生成迁移时回退到 EnsureCreated，避免宿主无法启动
            await db.Database.EnsureCreatedAsync(ct);
            return;
        }

        var creator = db.GetService<IRelationalDatabaseCreator>();
        if (!await creator.ExistsAsync(ct) || !await creator.HasTablesAsync(ct))
        {
            await db.Database.MigrateAsync(ct);
            return;
        }

        // 存量库没有迁移历史：写入基线，避免首次迁移重复建表失败
        if (!(await db.Database.GetAppliedMigrationsAsync(ct)).Any())
            await WriteBaselineAsync(db, ct);

        await db.Database.MigrateAsync(ct);
    }

    /// <summary>为存量库写入 InitialCreate 基线记录（结构已存在，仅补记历史）。</summary>
    private static async Task WriteBaselineAsync(ClinicDbContext db, CancellationToken ct)
    {
        var history = db.GetService<IHistoryRepository>();
        var firstMigration = db.Database.GetMigrations().First();
        var productVersion = typeof(DbContext).Assembly.GetName().Version?.ToString() ?? "9.0.0";

        await db.Database.ExecuteSqlRawAsync(history.GetCreateIfNotExistsScript(), ct);
        await db.Database.ExecuteSqlRawAsync(
            history.GetInsertScript(new HistoryRow(firstMigration, productVersion)), ct);
    }
}
