using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Clinic.Infrastructure.Data;

/// <summary>
/// 设计时 DbContext 工厂：仅由 <c>dotnet ef migrations</c> 使用（PostgreSQL 提供程序）。
/// 运行时不经过该工厂，连接串只用于推导迁移脚本。
/// </summary>
public sealed class ClinicDbContextFactory : IDesignTimeDbContextFactory<ClinicDbContext>
{
    public ClinicDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=clinic_web;Username=clinic")
            .Options;
        return new ClinicDbContext(options);
    }
}
