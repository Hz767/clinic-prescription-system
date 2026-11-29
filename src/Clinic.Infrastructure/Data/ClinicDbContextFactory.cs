using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Clinic.Infrastructure.Data;

/// <summary>
/// 设计时 DbContext 工厂：仅由 <c>dotnet ef migrations</c> 使用（SQLite 提供程序）。
/// 运行时不经过该工厂，连接串只用于推导迁移脚本，不参与实际数据访问。
/// </summary>
public sealed class ClinicDbContextFactory : IDesignTimeDbContextFactory<ClinicDbContext>
{
    public ClinicDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseSqlite("Data Source=clinic.db")
            .Options;
        return new ClinicDbContext(options);
    }
}
