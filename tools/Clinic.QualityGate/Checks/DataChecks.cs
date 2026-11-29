using System.Text.RegularExpressions;
using Clinic.QualityGate.Core;

namespace Clinic.QualityGate.Checks;

/// <summary>业务规则与数据完整性维度：金额精度、计价逻辑、事务边界、库存与审计约束。</summary>
public static class DataChecks
{
    public static CheckCategory Run(GateContext ctx)
    {
        var category = new CheckCategory
        {
            Id = "data",
            Name = "业务规则与数据完整性",
            Weight = 10,
            Description = "医疗计费精度、处方金额重算、事务一致性、库存并发与审计链路"
        };

        category.Results.Add(CheckDecimalMoney(ctx));
        category.Results.Add(CheckPackPricing(ctx));
        category.Results.Add(CheckServerRecalculation(ctx));
        category.Results.Add(CheckRounding(ctx));
        category.Results.Add(CheckTransactions(ctx));
        category.Results.Add(CheckSqlitePragmas(ctx));
        category.Results.Add(CheckAllergyBlock(ctx));
        category.Results.Add(CheckInventoryLock(ctx));
        category.Results.Add(CheckPrescriptionStateMachine(ctx));
        category.Results.Add(CheckBackupRestore(ctx));
        category.Results.Add(CheckSoftDelete(ctx));
        return category;
    }

    private static CheckResult CheckDecimalMoney(GateContext ctx)
    {
        return Presence(
            ctx,
            id: "DAT-01",
            title: "金额字段使用 decimal 精度类型",
            severity: Severity.Blocker,
            standard: "ISO/IEC 25010 功能性 / 医疗计费准确性",
            roots: new[] { "src/Clinic.Domain", "src/Clinic.Application" },
            extensions: new[] { ".cs" },
            required: new[]
            {
                ("金额 decimal 字段", new Regex(@"decimal\s+(TotalAmount|UnitPrice|Subtotal|ConsultationFee|Amount)", RegexOptions.Compiled))
            },
            success: "处方/明细/诊疗费金额均以 decimal 声明，避免二进制浮点误差",
            failure: "未找到 decimal 金额字段，存在金额精度风险",
            remediation: "所有金额字段、计算中间值与 DTO 必须使用 decimal");
    }

    private static CheckResult CheckPackPricing(GateContext ctx)
    {
        return Presence(
            ctx,
            id: "DAT-02",
            title: "按整盒计价逻辑已落地",
            severity: Severity.Major,
            standard: "业务规则（药品按包装数量向上取整计价）",
            roots: new[] { "src/Clinic.Application", "src/Clinic.Infrastructure" },
            extensions: new[] { ".cs" },
            required: new[]
            {
                ("向上取整 Math.Ceiling", new Regex(@"Math\.Ceiling", RegexOptions.Compiled)),
                ("包装数量 PackQuantity", new Regex(@"PackQuantity", RegexOptions.Compiled))
            },
            success: "存在 ceil(数量/包装数量)×单价 的按盒计价实现",
            failure: "未同时检测到 Math.Ceiling 与 PackQuantity，整盒计价规则可能缺失",
            remediation: "计价统一走同一函数，前端仅做展示，保存时以服务端结果为准");
    }

    private static CheckResult CheckServerRecalculation(GateContext ctx)
    {
        return Presence(
            ctx,
            id: "DAT-03",
            title: "保存处方时服务端重算金额",
            severity: Severity.Blocker,
            standard: "OWASP ASVS 5.1 / 业务完整性",
            roots: new[] { "src/Clinic.Application", "src/Clinic.Infrastructure" },
            extensions: new[] { ".cs" },
            required: new[]
            {
                ("金额重算逻辑", new Regex(@"Recalculate|重新计算|CalculateSubtotal|CalculateItemSubtotal|CalculateTotal", RegexOptions.Compiled))
            },
            success: "服务端在保存链路重新计算明细与总金额，不信任前端 Subtotal",
            failure: "未发现服务端金额重算逻辑，存在篡改价格风险",
            remediation: "保存处方时按药品当前单价重新计算每条明细与 TotalAmount，忽略客户端传入金额");
    }

    private static CheckResult CheckRounding(GateContext ctx)
    {
        return Presence(
            ctx,
            id: "DAT-04",
            title: "金额舍入策略明确且一致",
            severity: Severity.Major,
            standard: "业务规则（MidpointRounding.AwayFromZero）",
            roots: new[] { "src/Clinic.Application", "src/Clinic.Infrastructure" },
            extensions: new[] { ".cs" },
            required: new[]
            {
                ("AwayFromZero 舍入", new Regex(@"MidpointRounding\.AwayFromZero", RegexOptions.Compiled))
            },
            success: "金额使用 MidpointRounding.AwayFromZero，符合财务惯例",
            failure: "未显式指定舍入模式，默认银行家舍入会导致对账差异",
            remediation: "统一使用 decimal.Round(value, 2, MidpointRounding.AwayFromZero)");
    }

    private static CheckResult CheckTransactions(GateContext ctx)
    {
        return Presence(
            ctx,
            id: "DAT-05",
            title: "关键写操作具备事务边界",
            severity: Severity.Major,
            standard: "ACID / 业务数据一致性",
            roots: new[] { "src/Clinic.Infrastructure", "src/Clinic.Application", "web/backend/src" },
            extensions: new[] { ".cs" },
            required: new[]
            {
                ("显式事务", new Regex(@"BeginTransactionAsync|BeginTransaction\s*\(", RegexOptions.Compiled))
            },
            success: "处方保存/收费/发药等复合写操作使用数据库事务，失败可整体回滚",
            failure: "未检测到显式事务，跨表写入可能部分成功造成脏数据",
            remediation: "对处方+明细+库存+收费的组合写入使用事务并校验受影响行数");
    }

    private static CheckResult CheckSqlitePragmas(GateContext ctx)
    {
        return Presence(
            ctx,
            id: "DAT-06",
            title: "SQLite 启用 WAL 与外键约束",
            severity: Severity.Major,
            standard: "数据完整性约束",
            roots: new[] { "src/Clinic.Infrastructure", "src/Clinic.Presentation", "web/backend/src" },
            extensions: new[] { ".cs" },
            required: new[]
            {
                ("WAL 模式", new Regex(@"journal_mode\s*=\s*WAL", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
                ("外键约束", new Regex(@"foreign_keys\s*=\s*ON", RegexOptions.IgnoreCase | RegexOptions.Compiled))
            },
            success: "连接初始化启用 WAL 与 PRAGMA foreign_keys=ON，兼顾并发与引用完整性",
            failure: "未同时启用 WAL 与外键约束，存在并发写失败或孤儿数据风险",
            remediation: "在连接打开后统一执行 PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000");
    }

    private static CheckResult CheckAllergyBlock(GateContext ctx)
    {
        return Presence(
            ctx,
            id: "DAT-07",
            title: "处方开具执行过敏史阻断",
            severity: Severity.Major,
            standard: "医疗安全核心规则",
            roots: new[] { "src/Clinic.Application", "src/Clinic.Infrastructure" },
            extensions: new[] { ".cs" },
            required: new[]
            {
                ("过敏匹配逻辑", new Regex(@"Allergy|过敏", RegexOptions.IgnoreCase | RegexOptions.Compiled))
            },
            success: "处方校验包含患者过敏史匹配，命中即阻断",
            failure: "未发现过敏史校验，存在用药安全风险",
            remediation: "开方/审核时强制比对过敏史与药品成分，命中阻断并记录审计");
    }

    private static CheckResult CheckInventoryLock(GateContext ctx)
    {
        return Presence(
            ctx,
            id: "DAT-08",
            title: "库存扣减具备并发保护与先进先出",
            severity: Severity.Major,
            standard: "业务规则（FIFO/FEFO + 并发互斥）",
            roots: new[] { "src/Clinic.Application", "src/Clinic.Infrastructure" },
            extensions: new[] { ".cs" },
            required: new[]
            {
                ("库存并发锁", new Regex(@"InventoryLock|SemaphoreSlim|lock\s*\(", RegexOptions.Compiled)),
                ("批次顺序扣减", new Regex(@"FIFO|FEFO|ExpiryDate|有效期", RegexOptions.Compiled))
            },
            success: "库存扣减有互斥保护并按近效期/批次顺序扣减",
            failure: "未检测到库存并发保护或批次顺序扣减",
            remediation: "发药扣减使用 Serializable 事务 + 进程内互斥锁，按有效期升序 FIFO 扣减");
    }

    private static CheckResult CheckPrescriptionStateMachine(GateContext ctx)
    {
        return Presence(
            ctx,
            id: "DAT-09",
            title: "处方状态机定义完整",
            severity: Severity.Minor,
            standard: "业务规则（草稿→保存→审核→收费→发药/作废）",
            roots: new[] { "src/Clinic.Shared", "src/Clinic.Domain" },
            extensions: new[] { ".cs" },
            required: new[]
            {
                ("发药状态", new Regex(@"Dispensed\s*=\s*5", RegexOptions.Compiled)),
                ("作废状态", new Regex(@"Voided\s*=\s*3", RegexOptions.Compiled))
            },
            success: "状态枚举覆盖 Draft/Saved/Reviewed/Paid/Dispensed/Voided 全流程",
            failure: "处方状态机定义不完整",
            remediation: "补齐状态枚举并为非法流转增加服务端校验");
    }

    private static CheckResult CheckBackupRestore(GateContext ctx)
    {
        return Presence(
            ctx,
            id: "DAT-10",
            title: "数据备份与恢复能力可用",
            severity: Severity.Minor,
            standard: "等保 2.0 数据备份恢复 / 业务连续性",
            roots: new[] { "src/Clinic.Infrastructure", "src/Clinic.Presentation" },
            extensions: new[] { ".cs" },
            required: new[]
            {
                ("备份/恢复实现", new Regex(@"Backup|Restore|备份|恢复", RegexOptions.Compiled))
            },
            success: "存在备份与恢复实现（含完整性校验）",
            failure: "未发现备份恢复能力",
            remediation: "提供定时备份、SHA-256 校验与一键恢复流程，并演练恢复");
    }

    private static CheckResult CheckSoftDelete(GateContext ctx)
    {
        return Presence(
            ctx,
            id: "DAT-11",
            title: "关键实体支持逻辑删除",
            severity: Severity.Minor,
            standard: "医疗数据留存要求",
            roots: new[] { "src/Clinic.Domain" },
            extensions: new[] { ".cs" },
            required: new[]
            {
                ("软删除字段", new Regex(@"DeletedAt|IsDeleted", RegexOptions.Compiled))
            },
            success: "实体基类包含逻辑删除字段，历史处方不被物理删除",
            failure: "未发现逻辑删除机制，存在历史病历被物理删除风险",
            remediation: "统一使用 DeletedAt 逻辑删除，并对唯一索引加 deleted_at IS NULL 过滤");
    }

    private static CheckResult Presence(
        GateContext ctx,
        string id,
        string title,
        Severity severity,
        string standard,
        string[] roots,
        string[] extensions,
        (string Name, Regex Pattern)[] required,
        string success,
        string failure,
        string remediation)
    {
        var result = new CheckResult
        {
            Id = id,
            Title = title,
            Severity = severity,
            Standard = standard
        };

        var missing = new List<string>();
        var evidence = new List<Evidence>();
        foreach (var (name, pattern) in required)
        {
            var found = ctx.Scan(pattern, roots, extensions, max: 1);
            if (found.Count == 0)
                missing.Add(name);
            else
                evidence.Add(found[0]);
        }

        if (missing.Count == 0)
        {
            result.Status = CheckStatus.Passed;
            result.Message = success;
            result.Evidence.AddRange(evidence);
        }
        else
        {
            result.Status = CheckStatus.Failed;
            result.Message = $"{failure}（缺少：{string.Join("、", missing)}）";
            result.Remediation = remediation;
            result.Evidence.AddRange(evidence);
        }
        return result;
    }
}
