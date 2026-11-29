using Clinic.Application.DTOs;
using Clinic.Application.Interfaces;
using Clinic.Application.Services;
using Clinic.Application.Session;
using Clinic.Application.Validators;
using Clinic.Domain.Entities;
using Clinic.Domain.Interfaces;
using Clinic.Shared.Enums;
using Clinic.UnitTests.Support;
using FluentValidation;

namespace Clinic.UnitTests.Services;

/// <summary>药品进销存服务测试：入库、手动出库、效期预警、库存汇总与药品清单导入。</summary>
public class InventoryServiceTests
{
    private readonly FakeRepository<DrugIn> _drugIns = new();
    private readonly FakeRepository<DrugOut> _drugOuts = new();
    private readonly FakeRepository<DrugStock> _stocks = new();
    private readonly FakeRepository<DrugMaster> _drugs = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FixedClock _clock = new();
    private readonly UserSession _session = new();
    private readonly RecordingAuditService _audit = new();
    private readonly InventoryService _service;

    public InventoryServiceTests()
    {
        _session.SetAuthenticated(1, "admin", "陈医生", UserRole.Doctor);
        _service = new InventoryService(
            _drugIns, _drugOuts, _stocks, _drugs, _unitOfWork, _clock,
            new StockInValidator(_clock), new PermissionChecker(_session), _audit, _session);
    }

    private DrugMaster AddDrug(string name = "阿莫西林胶囊", decimal? reorderLevel = null)
    {
        return _drugs.Seed(new DrugMaster
        {
            GenericNameCn = name,
            Spec = "0.25g×12粒",
            Unit = "盒",
            RetailPriceRef = 10m,
            ReorderLevel = reorderLevel
        });
    }

    [Fact]
    public async Task StockIn_ShouldCreateBatchAndAudit()
    {
        var drug = AddDrug();

        var id = await _service.StockInAsync(
            drug.Id, "B001", new DateOnly(2027, 1, 1), 100m, 5m, "国药", 1);

        Assert.True(id > 0);
        var stock = _stocks.Active.Single();
        Assert.Equal(100m, stock.QtyRemaining);
        Assert.Equal("B001", stock.BatchNo);
        Assert.Contains(_audit.Entries, e => e.Action == "STOCK_IN");
        Assert.Equal(1, _unitOfWork.CommitCount);
    }

    [Fact]
    public async Task StockIn_SameBatch_ShouldMergeQuantity()
    {
        var drug = AddDrug();
        await _service.StockInAsync(drug.Id, "B001", new DateOnly(2027, 1, 1), 10m, 5m, null, 1);
        await _service.StockInAsync(drug.Id, "B001", new DateOnly(2027, 1, 1), 15m, 6m, null, 1);

        Assert.Single(_stocks.Active);
        Assert.Equal(25m, _stocks.Active[0].QtyRemaining);
        Assert.Equal(2, _drugIns.Active.Count);
    }

    [Fact]
    public async Task StockIn_WhenDrugMissing_ShouldThrow()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.StockInAsync(999, "B001", new DateOnly(2027, 1, 1), 10m, 5m, null, 1));
    }

    [Fact]
    public async Task StockIn_WhenExpiryNotAfterToday_ShouldThrowValidation()
    {
        var drug = AddDrug();

        await Assert.ThrowsAsync<ValidationException>(() =>
            _service.StockInAsync(drug.Id, "B001", new DateOnly(2026, 5, 31), 10m, 5m, null, 1));
    }

    [Fact]
    public async Task StockOut_ShouldDeductByFifo()
    {
        var drug = AddDrug();
        _stocks.Seed(new DrugStock { DrugId = drug.Id, BatchNo = "late", ExpiryDate = new DateOnly(2027, 12, 1), QtyRemaining = 20m });
        _stocks.Seed(new DrugStock { DrugId = drug.Id, BatchNo = "early", ExpiryDate = new DateOnly(2026, 9, 1), QtyRemaining = 5m });

        await _service.StockOutAsync(drug.Id, 8, "报损", 1);

        Assert.Equal(17m, _stocks.Active.Single(s => s.BatchNo == "late").QtyRemaining);
        Assert.Equal(0m, _stocks.Active.Single(s => s.BatchNo == "early").QtyRemaining);
        Assert.Equal(2, _drugOuts.Active.Count);
        Assert.Contains(_audit.Entries, e => e.Action == "STOCK_OUT");
    }

    [Fact]
    public async Task StockOut_WhenInsufficient_ShouldRollback()
    {
        var drug = AddDrug();
        _stocks.Seed(new DrugStock { DrugId = drug.Id, BatchNo = "B1", ExpiryDate = new DateOnly(2027, 1, 1), QtyRemaining = 3m });

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.StockOutAsync(drug.Id, 5, "报损", 1));
        Assert.Equal(1, _unitOfWork.RollbackCount);
    }

    [Fact]
    public async Task StockOut_WhenAllExpired_ShouldThrow()
    {
        var drug = AddDrug();
        _stocks.Seed(new DrugStock { DrugId = drug.Id, BatchNo = "B1", ExpiryDate = new DateOnly(2026, 1, 1), QtyRemaining = 10m });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.StockOutAsync(drug.Id, 5, "报损", 1));
        Assert.Contains("均已过期", ex.Message);
    }

    [Fact]
    public async Task StockOut_WithInvalidArguments_ShouldThrow()
    {
        var drug = AddDrug();
        await Assert.ThrowsAsync<ArgumentException>(() => _service.StockOutAsync(drug.Id, 0, "报损", 1));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.StockOutAsync(drug.Id, 1, "  ", 1));
    }

    [Fact]
    public async Task ExpiryAlerts_ShouldListBatchesWithin30Days()
    {
        var drug = AddDrug();
        var today = ((IClock)_clock).BusinessToday;
        _stocks.Seed(new DrugStock { DrugId = drug.Id, BatchNo = "soon", ExpiryDate = today.AddDays(10), QtyRemaining = 8m });
        _stocks.Seed(new DrugStock { DrugId = drug.Id, BatchNo = "later", ExpiryDate = today.AddDays(90), QtyRemaining = 8m });

        var alerts = await _service.GetExpiryAlertsAsync();

        Assert.Single(alerts);
        Assert.Equal("soon", alerts[0].BatchNo);
        Assert.Equal(10, alerts[0].DaysRemaining);
    }

    [Fact]
    public async Task GetAllDrugs_ShouldComputeAvailabilityAndLowStock()
    {
        var drug = AddDrug(reorderLevel: 50m);
        _stocks.Seed(new DrugStock { DrugId = drug.Id, BatchNo = "B1", ExpiryDate = new DateOnly(2027, 1, 1), QtyRemaining = 20m });

        var result = await _service.GetAllDrugsAsync();

        var dto = Assert.Single(result);
        Assert.Equal(20m, dto.AvailableQty);
        Assert.True(dto.IsLowStock);
    }

    [Fact]
    public async Task StockSummary_ShouldAggregateBatches()
    {
        var drug = AddDrug();
        _stocks.Seed(new DrugStock { DrugId = drug.Id, BatchNo = "B1", ExpiryDate = new DateOnly(2027, 6, 1), QtyRemaining = 10m });
        _stocks.Seed(new DrugStock { DrugId = drug.Id, BatchNo = "B2", ExpiryDate = new DateOnly(2027, 3, 1), QtyRemaining = 5m });

        var summary = await _service.GetAllStockSummaryAsync();

        var row = Assert.Single(summary);
        Assert.Equal(15m, row.TotalQty);
        Assert.Equal(2, row.BatchCount);
        Assert.Equal(new DateOnly(2027, 3, 1), row.EarliestExpiry);
    }

    [Fact]
    public async Task GetStockBatches_ShouldSortByExpiry()
    {
        var drug = AddDrug();
        _stocks.Seed(new DrugStock { DrugId = drug.Id, BatchNo = "B2", ExpiryDate = new DateOnly(2027, 3, 1), QtyRemaining = 5m });
        _stocks.Seed(new DrugStock { DrugId = drug.Id, BatchNo = "B1", ExpiryDate = new DateOnly(2027, 1, 1), QtyRemaining = 5m });

        var batches = await _service.GetStockBatchesAsync(drug.Id);

        Assert.Equal(2, batches.Count);
        Assert.Equal("B1", batches[0].BatchNo);
        Assert.Equal("阿莫西林胶囊", batches[0].DrugName);
    }

    [Fact]
    public async Task StockInHistory_ShouldFilterByDate()
    {
        var drug = AddDrug();
        await _service.StockInAsync(drug.Id, "B1", new DateOnly(2027, 1, 1), 10m, 5m, "国药", 1);
        var record = _drugIns.Active.Single();
        record.ReceivedAt = new DateTime(2026, 5, 1, 9, 0, 0);

        await _service.StockInAsync(drug.Id, "B2", new DateOnly(2027, 1, 1), 10m, 5m, "国药", 1);
        _drugIns.Active.Single(d => d.BatchNo == "B2").ReceivedAt = new DateTime(2026, 6, 1, 9, 0, 0);

        var filtered = await _service.GetStockInHistoryAsync(
            new DateTime(2026, 5, 20), new DateTime(2026, 6, 10));

        var row = Assert.Single(filtered);
        Assert.Equal("B2", row.BatchNo);
        Assert.Equal("阿莫西林胶囊", row.DrugName);
    }

    [Fact]
    public async Task ImportNationalDrugList_ShouldDedupeAndClassifyAntibiotics()
    {
        // 库内已有同名同剂型药品（去重键 = 通用名 + 剂型）
        _drugs.Seed(new DrugMaster { GenericNameCn = "阿莫西林胶囊", Spec = "胶囊剂", Unit = "盒" });
        var entries = new List<NationalDrugEntryDto>
        {
            new("阿莫西林胶囊", "全身用抗感染药[胶囊剂]", "中国"),
            new("头孢克洛胶囊", "全身用抗感染药[胶囊剂]", "中国"),
            new("美罗培南", "全身用抗感染药[注射剂]", "中国"),
            new("布洛芬片", "解热镇痛药[片剂]", "中国"),
            new("  ", "", "")
        };

        var result = await _service.ImportNationalDrugListAsync(entries);

        Assert.Equal(5, result.Total);
        Assert.Equal(3, result.Imported);
        Assert.Equal(1, result.SkippedExisting);
        Assert.Equal(1, result.SkippedInvalid);
        Assert.Equal(2, result.AntibioticCount);
        Assert.Equal(1, result.RestrictedCount);
        Assert.Contains(_drugs.Active, d => d.GenericNameCn == "美罗培南" && d.AntibioticLevel == AntibioticLevel.Restricted);
        Assert.Contains(_audit.Entries, e => e.Action == "DRUG_CATALOG_IMPORT");
    }

    [Fact]
    public async Task ImportNationalDrugList_WhenEmpty_ShouldReturnWarning()
    {
        var result = await _service.ImportNationalDrugListAsync(Array.Empty<NationalDrugEntryDto>());

        Assert.Equal(0, result.Imported);
        Assert.NotEmpty(result.SampleErrors);
    }
}
