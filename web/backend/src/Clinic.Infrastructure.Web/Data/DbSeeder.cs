using System.Security.Cryptography;
using Clinic.Domain.Entities;
using Clinic.Domain.Interfaces;
using Clinic.Shared.Enums;
using Microsoft.EntityFrameworkCore;

namespace Clinic.Infrastructure.Data;

/// <summary>
/// 数据库种子数据初始化器（Web 版）。
/// 与内核 Clinic.Infrastructure.Data.DbSeeder 保持相同逻辑（零漂移），
/// 首次 Web 启动时创建默认账户、样本患者与药品目录。幂等：已存在数据时跳过。
/// </summary>
public static class DbSeeder
{
    /// <param name="initialPassword">
    /// 首次建库时内置账号的初始口令；为 null/空白时生成一次性随机口令。
    /// 已有用户时忽略该参数（不会改动存量账号口令）。
    /// </param>
    /// <returns>实际使用的初始口令（由调用方写入 secrets 并提示）；已有用户时返回 null。</returns>
    public static async Task<string?> SeedAsync(
        ClinicDbContext db,
        IPasswordHasher passwordHasher,
        IEncryptionService encryptionService,
        string? initialPassword = null,
        CancellationToken ct = default)
    {
        var seededPassword = await SeedUsersAsync(db, passwordHasher, initialPassword, ct);
        await SeedSamplePatientsAsync(db, encryptionService, ct);
        await SeedSampleDrugsAsync(db, ct);
        await db.SaveChangesAsync(ct);
        await SeedDrugStocksAsync(db, ct);
        await SeedDrugInteractionsAsync(db, ct);
        await db.SaveChangesAsync(ct);
        return seededPassword;
    }

    /// <summary>生成 20 位一次性随机口令（大小写字母 + 数字 + 符号），仅用于全新数据库首次播种。</summary>
    public static string GenerateInitialPassword()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*-_=+";
        var bytes = RandomNumberGenerator.GetBytes(20);
        var chars = new char[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
            chars[i] = alphabet[bytes[i] % alphabet.Length];
        return new string(chars);
    }

    private static async Task<string?> SeedUsersAsync(
        ClinicDbContext db, IPasswordHasher passwordHasher, string? initialPassword, CancellationToken ct)
    {
        if (await db.SysUsers.AnyAsync(ct))
            return null;

        var now = DateTime.UtcNow;
        var seededPassword = string.IsNullOrWhiteSpace(initialPassword)
            ? GenerateInitialPassword()
            : initialPassword;
        var defaultPassword = passwordHasher.Hash(seededPassword);

        db.SysUsers.AddRange(
            new SysUser { Username = "admin", DisplayName = "陈医生", Role = UserRole.Doctor, PasswordHash = defaultPassword, IsActive = true, MustChangePassword = true, CreatedAt = now },
            new SysUser { Username = "nurse", DisplayName = "护士", Role = UserRole.Nurse, PasswordHash = defaultPassword, IsActive = true, MustChangePassword = true, CreatedAt = now },
            new SysUser { Username = "reader", DisplayName = "只读用户", Role = UserRole.Readonly, PasswordHash = defaultPassword, IsActive = true, MustChangePassword = true, CreatedAt = now },
            new SysUser { Username = "pharmacist", DisplayName = "药师", Role = UserRole.Pharmacist, PasswordHash = defaultPassword, IsActive = true, MustChangePassword = true, CreatedAt = now }
        );

        return seededPassword;
    }

    private static async Task SeedSamplePatientsAsync(
        ClinicDbContext db, IEncryptionService encryption, CancellationToken ct)
    {
        if (await db.Patients.AnyAsync(ct))
            return;

        var now = DateTime.UtcNow;
        var patients = new[]
        {
            (Name: "张三", Gender: "男", Phone: "13800001111", Allergies: "青霉素", History: "高血压病史3年", ChronicTags: "高血压", Tags: (string?)"高血压随访",
             Weight: 75.0m, Temperature: 36.5m, SystolicBP: 145, DiastolicBP: 92, HeartRate: 78),
            (Name: "李四", Gender: "女", Phone: "13800002222", Allergies: (string?)null, History: (string?)null, ChronicTags: (string?)null, Tags: (string?)null,
             Weight: 52.0m, Temperature: 36.8m, SystolicBP: 110, DiastolicBP: 70, HeartRate: 72),
            (Name: "王五", Gender: "男", Phone: "13900003333", Allergies: "磺胺类", History: "糖尿病史5年", ChronicTags: "糖尿病", Tags: (string?)null,
             Weight: 80.5m, Temperature: 37.2m, SystolicBP: 130, DiastolicBP: 85, HeartRate: 82),
            (Name: "张丽", Gender: "女", Phone: "13600004444", Allergies: (string?)null, History: "过敏性鼻炎", ChronicTags: (string?)null, Tags: (string?)null,
             Weight: 48.0m, Temperature: 36.6m, SystolicBP: 105, DiastolicBP: 65, HeartRate: 68),
            (Name: "赵六", Gender: "男", Phone: "13700005555", Allergies: "头孢类", History: (string?)null, ChronicTags: (string?)null, Tags: (string?)null,
             Weight: 68.0m, Temperature: 36.7m, SystolicBP: 120, DiastolicBP: 80, HeartRate: 75),
        };

        foreach (var (name, gender, phone, allergies, history, chronicTags, tags, weight, temperature, systolicBP, diastolicBP, heartRate) in patients)
        {
            db.Patients.Add(new Patient
            {
                Name = name,
                Gender = gender,
                PhoneEncrypted = encryption.Encrypt(phone),
                PhoneHash = encryption.HashPhone(phone),
                Allergies = allergies,
                History = history,
                ChronicTags = chronicTags,
                Tags = tags,
                Weight = weight,
                Temperature = temperature,
                SystolicBP = systolicBP,
                DiastolicBP = diastolicBP,
                HeartRate = heartRate,
                CreatedAt = now
            });
        }
    }

    private static async Task SeedSampleDrugsAsync(ClinicDbContext db, CancellationToken ct)
    {
        if (await db.DrugMasters.AnyAsync(ct))
            return;

        var samples = new[]
        {
            new DrugMaster { GenericNameCn = "阿莫西林胶囊", GenericNameEn = "Amoxicillin Capsules", Spec = "0.25g×24粒", Unit = "盒", IsAntibiotic = true, AntibioticLevel = AntibioticLevel.NonRestricted, RetailPriceRef = 12.50m, ReorderLevel = 20m, ContraindicationTags = "青霉素类", CreatedAt = DateTime.UtcNow },
            new DrugMaster { GenericNameCn = "布洛芬片", GenericNameEn = "Ibuprofen Tablets", Spec = "0.2g×100片", Unit = "瓶", IsAntibiotic = false, AntibioticLevel = AntibioticLevel.None, RetailPriceRef = 8.00m, ReorderLevel = 30m, ContraindicationTags = "NSAIDs", CreatedAt = DateTime.UtcNow },
            new DrugMaster { GenericNameCn = "复方甘草片", GenericNameEn = "Compound Licorice Tablets", Spec = "100片", Unit = "瓶", IsAntibiotic = false, AntibioticLevel = AntibioticLevel.None, RetailPriceRef = 5.50m, CreatedAt = DateTime.UtcNow },
            new DrugMaster { GenericNameCn = "头孢克洛胶囊", GenericNameEn = "Cefaclor Capsules", Spec = "0.25g×12粒", Unit = "盒", IsAntibiotic = true, AntibioticLevel = AntibioticLevel.Restricted, RetailPriceRef = 25.00m, ContraindicationTags = "头孢类", CreatedAt = DateTime.UtcNow },
            new DrugMaster { GenericNameCn = "奥美拉唑肠溶胶囊", GenericNameEn = "Omeprazole Enteric Capsules", Spec = "20mg×14粒", Unit = "盒", IsAntibiotic = false, AntibioticLevel = AntibioticLevel.None, RetailPriceRef = 18.00m, CreatedAt = DateTime.UtcNow }
        };

        db.DrugMasters.AddRange(samples);
    }

    private static async Task SeedDrugStocksAsync(ClinicDbContext db, CancellationToken ct)
    {
        if (await db.DrugStocks.AnyAsync(ct))
            return;

        var drugs = await db.DrugMasters.ToListAsync(ct);
        if (drugs.Count == 0)
            return;

        var now = DateTime.UtcNow;
        var expiry = DateOnly.FromDateTime(now.AddDays(365));

        foreach (var drug in drugs)
        {
            db.DrugStocks.Add(new DrugStock
            {
                DrugId = drug.Id,
                BatchNo = $"SEED-{now:yyyyMMdd}",
                ExpiryDate = expiry,
                QtyRemaining = 100m,
                CostPrice = drug.CostPriceRef ?? 0m,
                Supplier = "种子数据",
                ReceivedAt = now
            });
        }
    }

    private static async Task SeedDrugInteractionsAsync(ClinicDbContext db, CancellationToken ct)
    {
        if (await db.DrugInteractions.AnyAsync(ct))
            return;

        var now = DateTime.UtcNow;
        var interactions = new[]
        {
            new DrugInteraction { DdinterIdA = 1, DrugNameA = "阿莫西林", DdinterIdB = 2, DrugNameB = "头孢克洛", Level = DrugInteractionLevel.Major, SourceAtcCode = "J01CA04/J01DC02", ImportedAt = now },
            new DrugInteraction { DdinterIdA = 3, DrugNameA = "布洛芬", DdinterIdB = 4, DrugNameB = "阿司匹林", Level = DrugInteractionLevel.Major, SourceAtcCode = "M01AE01/N02BA01", ImportedAt = now },
            new DrugInteraction { DdinterIdA = 5, DrugNameA = "奥美拉唑", DdinterIdB = 2, DrugNameB = "头孢克洛", Level = DrugInteractionLevel.Moderate, SourceAtcCode = "A02BC01/J01DC02", ImportedAt = now },
            new DrugInteraction { DdinterIdA = 3, DrugNameA = "布洛芬", DdinterIdB = 6, DrugNameB = "复方甘草片", Level = DrugInteractionLevel.Minor, SourceAtcCode = "M01AE01/R05DA", ImportedAt = now }
        };

        db.DrugInteractions.AddRange(interactions);
    }
}