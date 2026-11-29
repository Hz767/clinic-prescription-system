using System.Linq.Expressions;
using Clinic.Domain.Common;
using Clinic.Domain.Interfaces;

namespace Clinic.UnitTests.Support;

/// <summary>
/// 内存仓储：按基础设施仓储语义实现（过滤软删除、Id 自增、全量内存查询），
/// 使应用层服务可以在无数据库的情况下被完整测试。
/// </summary>
public sealed class FakeRepository<T> : IRepository<T> where T : Entity
{
    private readonly List<T> _items = new();
    private long _nextId = 1;

    /// <summary>包含已软删除记录的全部实体（用于断言软删除行为）。</summary>
    public IReadOnlyList<T> All => _items;

    /// <summary>未删除的实体。</summary>
    public IReadOnlyList<T> Active => _items.Where(e => e.DeletedAt is null).ToList();

    /// <summary>预置实体（相当于测试夹具插入数据）。</summary>
    public T Seed(T entity)
    {
        AssignId(entity);
        _items.Add(entity);
        return entity;
    }

    public Task<T?> GetByIdAsync(long id, CancellationToken ct = default) =>
        Task.FromResult(_items.FirstOrDefault(e => e.Id == id && e.DeletedAt is null));

    public Task<IReadOnlyList<T>> FindAsync(
        Expression<Func<T, bool>> predicate, CancellationToken ct = default)
    {
        var filter = predicate.Compile();
        IReadOnlyList<T> result = _items
            .Where(e => e.DeletedAt is null && filter(e))
            .ToList();
        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<T>> GetAllAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<T>>(_items.Where(e => e.DeletedAt is null).ToList());

    public Task AddAsync(T entity, CancellationToken ct = default)
    {
        AssignId(entity);
        _items.Add(entity);
        return Task.CompletedTask;
    }

    public void Update(T entity)
    {
        // 内存对象即同一引用，无需额外处理
    }

    public void SoftDelete(T entity) => entity.DeletedAt = DateTime.UtcNow;

    public Task<bool> ExistsAsync(
        Expression<Func<T, bool>> predicate, CancellationToken ct = default)
    {
        var filter = predicate.Compile();
        return Task.FromResult(_items.Any(e => e.DeletedAt is null && filter(e)));
    }

    public Task<int> CountAsync(
        Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default)
    {
        var filter = predicate?.Compile();
        return Task.FromResult(_items.Count(e => e.DeletedAt is null && (filter?.Invoke(e) ?? true)));
    }

    private void AssignId(T entity)
    {
        if (entity.Id == 0)
            entity.Id = _nextId++;
        else
            _nextId = Math.Max(_nextId, entity.Id + 1);
    }
}

/// <summary>工作单元替身：仅记录事务调用次数，便于断言提交/回滚行为。</summary>
public sealed class FakeUnitOfWork : IUnitOfWork
{
    public int BeginCount { get; private set; }
    public int CommitCount { get; private set; }
    public int RollbackCount { get; private set; }
    public int SaveCount { get; private set; }

    public Task BeginTransactionAsync(CancellationToken ct = default)
    {
        BeginCount++;
        return Task.CompletedTask;
    }

    public Task CommitAsync(CancellationToken ct = default)
    {
        CommitCount++;
        return Task.CompletedTask;
    }

    public Task RollbackAsync(CancellationToken ct = default)
    {
        RollbackCount++;
        return Task.CompletedTask;
    }

    public Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        SaveCount++;
        return Task.FromResult(0);
    }

    public void Dispose()
    {
    }
}

/// <summary>固定时钟：让处方编号年份、效期判断、锁定时间等逻辑可确定性测试。</summary>
public sealed class FixedClock : IClock
{
    public DateTime UtcNow { get; set; } = new(2026, 6, 1, 2, 0, 0, DateTimeKind.Utc);

    public DateTime Now { get; set; } = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Local);
}
