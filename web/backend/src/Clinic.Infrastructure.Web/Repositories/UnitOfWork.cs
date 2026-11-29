using System.Data;
using Clinic.Domain.Interfaces;
using Clinic.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Clinic.Infrastructure.Repositories;

/// <summary>
/// 工作单元实现（Web 版）。管理 EF Core 事务边界。
/// 处方保存、库存扣减、日志写入打包在同一个事务内。
/// 数据库为 PostgreSQL，隔离级别使用 ReadCommitted（见 BeginTransactionAsync 注释）。
/// </summary>
public class UnitOfWork : IUnitOfWork
{
    private readonly ClinicDbContext _context;
    private IDbContextTransaction? _transaction;
    private readonly object _transactionLock = new();

    public UnitOfWork(ClinicDbContext context)
    {
        _context = context;
    }

    public async Task BeginTransactionAsync(CancellationToken ct = default)
    {
        // 重复 BeginTransaction 保护：不支持嵌套事务
        if (_transaction is not null)
            throw new InvalidOperationException("事务已存在，不支持嵌套事务");

        // PostgreSQL 使用默认的 ReadCommitted 隔离级别。
        // 不能照搬 SQLite 版的 Serializable：PG 的 SERIALIZABLE 在并发写时会抛
        // 40001（could not serialize access due to concurrent update），而本层没有
        // “整段业务重试”机制，会把偶发冲突放大成 500 错误。
        // 库存并发（扣减/回退/入库/出库）由应用层共享锁 InventoryLock 串行化；
        // 若将来改为多实例部署，需改用 SELECT ... FOR UPDATE 行锁或引入事务重试。
        _transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
    }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        if (_transaction is null)
            throw new InvalidOperationException("No active transaction to commit.");

        try
        {
            await _context.SaveChangesAsync(ct);
            await _transaction.CommitAsync(ct);
        }
        finally
        {
            await _transaction.DisposeAsync();
            _transaction = null;
        }
    }

    public async Task RollbackAsync(CancellationToken ct = default)
    {
        if (_transaction is null)
            return;

        await _transaction.RollbackAsync(ct);
        await _transaction.DisposeAsync();
        _transaction = null;
    }

    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        return await _context.SaveChangesAsync(ct);
    }

    public void Dispose()
    {
        _transaction?.Dispose();
        GC.SuppressFinalize(this);
    }
}
