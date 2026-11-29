namespace Clinic.Domain.Interfaces;

/// <summary>
/// 时钟抽象。用于可测试的时间注入。
/// 生产环境使用 SystemClock，测试环境使用 FixedClock。
/// </summary>
public interface IClock
{
    DateTime UtcNow { get; }
    DateTime Now { get; }

    /// <summary>
    /// 将“业务日历时间”（如用户选择的本地日期）转换为与持久化时间戳相同的存储基准，
    /// 供日期区间查询使用。
    /// 默认实现（WPF/SQLite，按本地时间入库）原样返回；
    /// Web/PostgreSQL 以 UTC 入库，由 SystemClock 覆写为按业务时区转 UTC，避免日报/筛选偏移。
    /// </summary>
    DateTime ToStorageTime(DateTime businessTime) => businessTime;

    /// <summary>
    /// 将持久化时间戳转换为“业务本地时间”（用于年龄计算、展示等）。
    /// 默认实现（WPF/SQLite，本地时间入库）原样返回；
    /// Web/PostgreSQL（UTC 入库）由 SystemClock 覆写为按业务时区转换。
    /// </summary>
    DateTime ToBusinessTime(DateTime storageTime) => storageTime;

    /// <summary>
    /// 当前业务日期（本地日历日）。
    /// Web 端按业务时区取 UTC 时间对应的本地日期，避免处方编号年份、
    /// 效期预警/过期判定在跨零点时相差一天。
    /// </summary>
    DateOnly BusinessToday => DateOnly.FromDateTime(Now);
}
