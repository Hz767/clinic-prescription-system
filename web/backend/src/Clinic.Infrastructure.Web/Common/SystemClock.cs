using Clinic.Domain.Interfaces;

namespace Clinic.Infrastructure.Common;

/// <summary>
/// 系统时钟实现（Web 版，PostgreSQL）。
/// 数据库列类型为 timestamptz（仅接受 Kind=Utc 的 DateTime），故 Now 与 UtcNow 均返回
/// UtcNow，保证 `_clock.Now` 写入的业务时间戳（如收费流水 OccurredAt）与
/// Repository.AddAsync 写入的 CreatedAt（UtcNow）时间口径一致，避免 Kind=Local 触发 Npgsql 异常。
///
/// 时区口径：前端传来的日期是“业务本地日历日”（如 2026-11-30），
/// 而库内是 UTC 时间戳，因此 <see cref="ToStorageTime"/> 按业务时区（默认 Asia/Shanghai）
/// 把本地日期边界换算为 UTC，保证日报与日期筛选落在正确的业务日窗口。
/// 业务时区可通过环境变量 CLINIC_TIMEZONE 覆盖。
/// </summary>
public class SystemClock : IClock
{
    private static readonly TimeZoneInfo BusinessTimeZone = ResolveBusinessTimeZone();

    public DateTime UtcNow => DateTime.UtcNow;
    public DateTime Now => DateTime.UtcNow;

    public DateTime ToStorageTime(DateTime businessTime) =>
        TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(businessTime, DateTimeKind.Unspecified), BusinessTimeZone);

    public DateTime ToBusinessTime(DateTime storageTime) =>
        TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(storageTime, DateTimeKind.Utc), BusinessTimeZone);

    public DateOnly BusinessToday => DateOnly.FromDateTime(ToBusinessTime(UtcNow));

    private static TimeZoneInfo ResolveBusinessTimeZone()
    {
        var configured = Environment.GetEnvironmentVariable("CLINIC_TIMEZONE");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(configured);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // 时区 ID 非法时回退默认业务时区，不影响服务启动
            }
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Shanghai");
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Local;
        }
    }
}
