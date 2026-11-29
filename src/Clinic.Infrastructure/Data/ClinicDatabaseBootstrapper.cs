using System.IO;
using Clinic.Domain.Interfaces;
using Clinic.Infrastructure.Backup;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Clinic.Infrastructure.Data;

/// <summary>
/// 启动期数据库引导：迁移、历史数据结构补齐、种子数据与初始口令生成。
/// 从 App 代码后台抽离，保持视图装配层不直接操作 DbContext（可测试、可复用）。
/// </summary>
public static class ClinicDatabaseBootstrapper
{
    /// <summary>
    /// 初始化数据库结构与种子数据。幂等：已有数据/已迁移的库不会重复写入。
    /// </summary>
    public static async Task InitializeAsync(IServiceProvider services, ILogger logger)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;

        // 检查并执行待恢复操作（恢复备份后重启时触发）
        var config = sp.GetRequiredService<IConfiguration>();
        var dbPath = config["Database:Path"] ?? "clinic.db";
        if (BackupService.TryExecutePendingRestore(dbPath))
        {
            // 恢复成功：数据库文件已被替换，后续迁移会作用于恢复后的库
            logger.LogInformation("[Startup] 已恢复备份数据库：{Path}", dbPath);
        }

        var db = sp.GetRequiredService<ClinicDbContext>();
        var passwordHasher = sp.GetRequiredService<IPasswordHasher>();
        var encryption = sp.GetRequiredService<IEncryptionService>();

        await DatabaseInitializer.InitializeAsync(db);
        await MigratePrescriptionVitalsAsync(db, logger);
        await MigrateP0P1ColumnsAsync(db, logger);
        await MigrateBrokenForeignKeysAsync(db, logger);

        // 初始口令：优先取配置 Seed:InitialPassword；未配置则生成一次性随机口令，
        // 仅在“全新数据库”播种时生效，已有账号的库不会被改动。
        var configuredSeedPassword = config["Seed:InitialPassword"];
        var seededPassword = await DbSeeder.SeedAsync(
            db, passwordHasher, encryption, configuredSeedPassword);
        if (!string.IsNullOrWhiteSpace(seededPassword) && string.IsNullOrWhiteSpace(configuredSeedPassword))
        {
            var passwordFile = PersistInitialPassword(seededPassword, config);
            logger.LogWarning(
                "首次建库已生成随机初始口令（账号 admin/nurse/reader/pharmacist 共用），首次登录后必须修改；" +
                "口令文件：{Path}", passwordFile);
        }

        // 注意：不再自动启动 llama.cpp，改为用户在登录时选择是否启用 AI 辅助
        // （避免低配置电脑因强行加载大模型导致系统卡顿或进程中断）
    }

    /// <summary>
    /// 将首次生成的初始口令写入 secrets 目录（gitignored），返回文件路径。
    /// 口令本身只写入文件与日志提示，不打印明文。
    /// </summary>
    private static string PersistInitialPassword(string password, IConfiguration config)
    {
        var secretsDir = config["Secrets:Dir"];
        if (string.IsNullOrWhiteSpace(secretsDir))
            secretsDir = Path.Combine(AppContext.BaseDirectory, "secrets");
        Directory.CreateDirectory(secretsDir);
        var path = Path.Combine(secretsDir, "initial-password.txt");
        File.WriteAllText(path, password);
        return path;
    }

    /// <summary>
    /// 手动迁移：为 Prescriptions 表添加体征字段（Weight/Temperature/SystolicBP/DiastolicBP/HeartRate）。
    /// 早期版本由 EnsureCreated 建库，缺少后续新增列，需手动 ALTER TABLE 补齐。
    /// </summary>
    private static async Task MigratePrescriptionVitalsAsync(ClinicDbContext db, ILogger logger)
    {
        var columnsToAdd = new (string Name, string Type)[]
        {
            ("Weight", "TEXT"),
            ("Temperature", "TEXT"),
            ("SystolicBP", "INTEGER"),
            ("DiastolicBP", "INTEGER"),
            ("HeartRate", "INTEGER")
        };

        foreach (var (name, type) in columnsToAdd)
        {
            try
            {
                await db.Database.ExecuteSqlRawAsync(
                    $"ALTER TABLE Prescriptions ADD COLUMN {name} {type};");
                logger.LogInformation("[Migration] Added column Prescriptions.{Name}", name);
            }
            catch (Microsoft.Data.Sqlite.SqliteException)
            {
                // 列已存在或表不存在，属于幂等迁移的正常分支
            }
        }
    }

    /// <summary>
    /// 手动迁移：P0-P1 新增列。
    /// - DrugMasters.ReorderLevel：补货阈值（低库存预警）
    /// - Patients.Tags：自定义标签（列表筛选）
    /// - Prescriptions.OverrideReason：临床覆盖理由（阻断项放行时记录）
    /// - Prescriptions.DispensedAt / DispensedBy：发药时间与操作人
    /// </summary>
    private static async Task MigrateP0P1ColumnsAsync(ClinicDbContext db, ILogger logger)
    {
        var migrations = new (string Table, string Column, string Type)[]
        {
            ("DrugMasters", "ReorderLevel", "REAL"),
            ("Patients", "Tags", "TEXT"),
            ("Prescriptions", "OverrideReason", "TEXT"),
            ("Prescriptions", "DispensedAt", "TEXT"),
            ("Prescriptions", "DispensedBy", "INTEGER")
        };

        foreach (var (table, column, type) in migrations)
        {
            try
            {
                await db.Database.ExecuteSqlRawAsync(
                    $"ALTER TABLE {table} ADD COLUMN {column} {type};");
                logger.LogInformation("[Migration] Added column {Table}.{Column}", table, column);
            }
            catch (Microsoft.Data.Sqlite.SqliteException)
            {
                // 列已存在或表不存在，属于幂等迁移的正常分支
            }
        }
    }

    /// <summary>
    /// 手动迁移：修复子表外键指向已删除旧表 drug_master_old 的问题。
    /// 历史版本重建 drug_master 表时未同步更新 drug_in/drug_stock/drug_out 的外键定义，
    /// 导致连接开启 PRAGMA foreign_keys=ON 后写入库存/出库表时报表不存在而整体回滚。
    /// 修复方式：双重重命名——ALTER TABLE RENAME 会同步更新所有引用该表的外键定义，
    /// 先把 drug_master 改名为 drug_master_old 再改回，即可把错误引用全部纠正为 drug_master。
    /// </summary>
    private static async Task MigrateBrokenForeignKeysAsync(ClinicDbContext db, ILogger logger)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
            await conn.OpenAsync();

        var tables = new List<string>();
        using (var listCmd = conn.CreateCommand())
        {
            listCmd.CommandText =
                "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%';";
            using var reader = await listCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                tables.Add(reader.GetString(0));
        }

        var affected = new List<string>();
        foreach (var table in tables)
        {
            using var fkCmd = conn.CreateCommand();
            fkCmd.CommandText = $"PRAGMA foreign_key_list(\"{table}\");";
            using var fkReader = await fkCmd.ExecuteReaderAsync();
            while (await fkReader.ReadAsync())
            {
                if (fkReader.GetString(2) == "drug_master_old")
                    affected.Add(table);
            }
        }

        if (affected.Count == 0)
            return;

        // drug_master 表本身必须存在（否则无可重命名的目标）
        using (var checkCmd = conn.CreateCommand())
        {
            checkCmd.CommandText =
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='drug_master';";
            var exists = Convert.ToInt64(await checkCmd.ExecuteScalarAsync()) > 0;
            if (!exists)
                return;
        }

        using (var offCmd = conn.CreateCommand())
        {
            offCmd.CommandText = "PRAGMA foreign_keys=OFF;";
            await offCmd.ExecuteNonQueryAsync();
        }

        try
        {
            using var renameOut = conn.CreateCommand();
            renameOut.CommandText = "ALTER TABLE drug_master RENAME TO drug_master_old;";
            await renameOut.ExecuteNonQueryAsync();

            using var renameBack = conn.CreateCommand();
            renameBack.CommandText = "ALTER TABLE drug_master_old RENAME TO drug_master;";
            await renameBack.ExecuteNonQueryAsync();
        }
        finally
        {
            using var onCmd = conn.CreateCommand();
            onCmd.CommandText = "PRAGMA foreign_keys=ON;";
            await onCmd.ExecuteNonQueryAsync();
        }

        logger.LogInformation(
            "[Migration] Fixed broken foreign keys (drug_master_old -> drug_master) in: {Tables}",
            string.Join(", ", affected));
    }
}
