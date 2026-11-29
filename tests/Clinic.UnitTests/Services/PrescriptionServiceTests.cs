using Clinic.Application.Services;
using Clinic.Application.Session;
using Clinic.Application.Validators;
using Clinic.Domain.Entities;
using Clinic.Shared.Enums;
using Clinic.UnitTests.Support;
using FluentValidation;

namespace Clinic.UnitTests.Services;

/// <summary>
/// 处方服务单元测试：覆盖开立、明细增删改、阻断校验、保存计价、发药扣减、作废冲正、
/// 审核、PDF 与历史查询等主链路与关键异常分支。
/// </summary>
public class PrescriptionServiceTests
{
    private const long DoctorUserId = 1;
    private const long PatientId = 1;

    private readonly FakeRepository<Prescription> _prescriptions = new();
    private readonly FakeRepository<PrescriptionItem> _items = new();
    private readonly FakeRepository<DrugMaster> _drugs = new();
    private readonly FakeRepository<DrugStock> _stocks = new();
    private readonly FakeRepository<DrugOut> _drugOuts = new();
    private readonly FakeRepository<DrugInteraction> _interactions = new();
    private readonly FakeRepository<Patient> _patients = new();
    private readonly FakeRepository<SysUser> _users = new();
    private readonly FakeRepository<PaymentLog> _payments = new();
    private readonly FakeRepository<AuditLog> _auditLogs = new();
    private readonly FakeRepository<SystemLog> _systemLogs = new();

    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FixedClock _clock = new();
    private readonly UserSession _session = new();
    private readonly PermissionChecker _permissionChecker;
    private readonly AuditService _auditService;
    private readonly FakePdfService _pdfService = new();
    private readonly FakeEncryptionService _encryption = new();
    private readonly PrescriptionService _service;

    public PrescriptionServiceTests()
    {
        _session.SetAuthenticated(DoctorUserId, "admin", "陈医生", UserRole.Doctor);
        _permissionChecker = new PermissionChecker(_session);
        _auditService = new AuditService(_auditLogs, _systemLogs, _session, _clock, _unitOfWork);
        _service = new PrescriptionService(
            _prescriptions, _items, _drugs, _stocks, _drugOuts, _interactions,
            _patients, _users, _payments, _unitOfWork, _clock,
            new CreatePrescriptionValidator(), new AddPrescriptionItemValidator(),
            _permissionChecker, _auditService, _pdfService, _encryption, _session);

        _users.Seed(new SysUser
        {
            Id = DoctorUserId,
            Username = "admin",
            DisplayName = "陈医生",
            Role = UserRole.Doctor,
            IsActive = true
        });
        _patients.Seed(new Patient
        {
            Id = PatientId,
            Name = "张三",
            Gender = "男",
            Dob = new DateOnly(1990, 1, 1),
            PhoneEncrypted = _encryption.Encrypt("13800001111"),
            PhoneHash = _encryption.HashPhone("13800001111")
        });
    }

    // ── 测试夹具 ──

    private DrugMaster AddDrug(
        string name, string spec = "0.25g×12粒", decimal price = 10m,
        AntibioticLevel antibioticLevel = AntibioticLevel.None, bool isToxic = false,
        string? contraindicationTags = null, string? nameEn = null)
    {
        var drug = new DrugMaster
        {
            GenericNameCn = name,
            GenericNameEn = nameEn,
            Spec = spec,
            Unit = "盒",
            RetailPriceRef = price,
            AntibioticLevel = antibioticLevel,
            IsAntibiotic = antibioticLevel != AntibioticLevel.None,
            IsToxicDrug = isToxic,
            ContraindicationTags = contraindicationTags
        };
        return _drugs.Seed(drug);
    }

    private DrugStock AddStock(long drugId, decimal qty, DateOnly expiry, string batchNo = "B1")
    {
        return _stocks.Seed(new DrugStock
        {
            DrugId = drugId,
            BatchNo = batchNo,
            ExpiryDate = expiry,
            QtyRemaining = qty,
            CostPrice = 5m,
            ReceivedAt = _clock.UtcNow
        });
    }

    private async Task<long> CreateDraftAsync(int type = (int)PrescriptionType.Normal, string? extendedReason = null)
    {
        return await _service.CreatePrescriptionAsync(
            PatientId, DoctorUserId, "头痛", "上呼吸道感染", "J06.9", type, extendedReason);
    }

    private async Task<long> AddItemAsync(long prescriptionId, DrugMaster drug, decimal qty = 6m, int durationDays = 3)
    {
        return await _service.AddPrescriptionItemAsync(
            prescriptionId, drug.Id, 1m, "片", "每日三次", "口服", durationDays, qty);
    }

    // ── 开立处方 ──

    [Fact]
    public async Task CreatePrescription_ShouldGenerateYearSequence_AndAudit()
    {
        var id = await CreateDraftAsync();

        var prescription = await _prescriptions.GetByIdAsync(id);
        Assert.NotNull(prescription);
        Assert.Equal("2026-00001", prescription!.NoYearSeq);
        Assert.Equal(PrescriptionStatus.Draft, prescription.Status);
        Assert.Equal("上呼吸道感染", prescription.DiagnosisText);
        Assert.Contains(_auditLogs.Active, a => a.Action == "PRESCRIPTION_CREATE");

        var second = await CreateDraftAsync();
        Assert.Equal("2026-00002", (await _prescriptions.GetByIdAsync(second))!.NoYearSeq);
    }

    [Fact]
    public async Task CreatePrescription_WithOtherDoctorId_ShouldThrowUnauthorized()
    {
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.CreatePrescriptionAsync(PatientId, 99, null, "诊断", null, 0, null));
    }

    [Fact]
    public async Task CreatePrescription_WithoutDiagnosis_ShouldThrowValidation()
    {
        await Assert.ThrowsAsync<ValidationException>(() =>
            _service.CreatePrescriptionAsync(PatientId, DoctorUserId, null, "   ", null, 0, null));
    }

    [Fact]
    public async Task CreatePrescription_WhenNurse_ShouldThrowUnauthorized()
    {
        _session.SetAuthenticated(2, "nurse", "护士", UserRole.Nurse);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => CreateDraftAsync());
    }

    // ── 添加明细 ──

    [Fact]
    public async Task AddItem_ShouldPriceByWholePack()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊", spec: "0.25g×12粒", price: 10m);

        var itemId1 = await AddItemAsync(id, drug, qty: 9m);
        var item1 = await _items.GetByIdAsync(itemId1);
        Assert.Equal(12m, item1!.PackQuantity);
        Assert.Equal(10m, item1.Subtotal); // 9 片 → 1 盒

        var id2 = await CreateDraftAsync();
        var itemId2 = await AddItemAsync(id2, drug, qty: 13m);
        var item2 = await _items.GetByIdAsync(itemId2);
        Assert.Equal(20m, item2!.Subtotal); // 13 片 → 2 盒
    }

    [Fact]
    public async Task AddItem_WhenSpecialAntibiotic_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("万古霉素", antibioticLevel: AntibioticLevel.Special);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => AddItemAsync(id, drug));
        Assert.Contains("特殊使用级", ex.Message);
    }

    [Fact]
    public async Task AddItem_WhenToxicDrug_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("某毒性药品", isToxic: true);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => AddItemAsync(id, drug));
        Assert.Contains("毒性药品", ex.Message);
    }

    [Fact]
    public async Task AddItem_WhenDurationExceedsNormalLimit_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("布洛芬片", spec: "100片", price: 8m);

        await Assert.ThrowsAsync<InvalidOperationException>(() => AddItemAsync(id, drug, durationDays: 8));
    }

    [Fact]
    public async Task AddItem_WithExtendedReason_ShouldAllowLongDuration()
    {
        var id = await CreateDraftAsync(extendedReason: "慢性病长期用药");
        var drug = AddDrug("布洛芬片", spec: "100片", price: 8m);

        var itemId = await AddItemAsync(id, drug, durationDays: 60);
        Assert.True(itemId > 0);
    }

    [Fact]
    public async Task AddItem_WhenEmergencyExceedsThreeDays_ShouldThrow()
    {
        var id = await CreateDraftAsync(type: (int)PrescriptionType.Emergency);
        var drug = AddDrug("布洛芬片", spec: "100片", price: 8m);

        await Assert.ThrowsAsync<InvalidOperationException>(() => AddItemAsync(id, drug, durationDays: 4));
    }

    [Fact]
    public async Task AddItem_WhenDuplicateDrug_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        await AddItemAsync(id, drug);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => AddItemAsync(id, drug));
        Assert.Contains("不允许重复添加", ex.Message);
    }

    [Fact]
    public async Task AddItem_WhenMoreThanFiveKinds_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        for (var i = 0; i < 5; i++)
            await AddItemAsync(id, AddDrug($"药品{i}"));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => AddItemAsync(id, AddDrug("第六种药")));
        Assert.Contains("不得超过 5 种", ex.Message);
    }

    [Fact]
    public async Task AddItem_WhenDrugMissing_ShouldReturnZero()
    {
        var id = await CreateDraftAsync();
        Assert.Equal(0, await AddItemAsync(id, new DrugMaster { Id = 999 }));
    }

    [Fact]
    public async Task AddItem_WhenPrescriptionSaved_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        AddStock(drug.Id, 100, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug);
        await _service.SavePrescriptionAsync(id);

        await Assert.ThrowsAsync<InvalidOperationException>(() => AddItemAsync(id, AddDrug("另一药品")));
    }

    // ── 修改 / 删除明细 ──

    [Fact]
    public async Task UpdateItem_ShouldRecalculateSubtotal()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊", price: 10m);
        var itemId = await AddItemAsync(id, drug, qty: 6m);

        var ok = await _service.UpdatePrescriptionItemAsync(
            id, itemId, 2m, "片", "每日两次", "口服", 5, 24m);

        Assert.True(ok);
        var item = await _items.GetByIdAsync(itemId);
        Assert.Equal(24m, item!.Qty);
        Assert.Equal(20m, item.Subtotal); // 24 片 → 2 盒
        Assert.Equal("每日两次", item.Frequency);
    }

    [Fact]
    public async Task UpdateItem_WhenItemMissing_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.UpdatePrescriptionItemAsync(id, 404, 1m, "片", "每日三次", "口服", 3, 6m));
    }

    [Fact]
    public async Task RemoveItem_ShouldSoftDelete()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        var itemId = await AddItemAsync(id, drug);

        await _service.RemovePrescriptionItemAsync(id, itemId);

        Assert.Null(await _items.GetByIdAsync(itemId));
        Assert.Single(_items.All, i => i.Id == itemId && i.DeletedAt is not null);
    }

    // ── 保存处方：阻断、计价、库存 ──

    [Fact]
    public async Task Save_WithoutItems_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SavePrescriptionAsync(id));
        Assert.Contains("没有明细", ex.Message);
    }

    [Fact]
    public async Task Save_ShouldRecalculateTotalIncludingConsultationFee()
    {
        var id = await _service.CreatePrescriptionAsync(
            PatientId, DoctorUserId, null, "诊断", null, 0, null, consultationFee: 15m);
        var drug = AddDrug("阿莫西林胶囊", price: 10m);
        AddStock(drug.Id, 100, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug, qty: 24m);

        var ok = await _service.SavePrescriptionAsync(id);

        Assert.True(ok);
        var prescription = await _prescriptions.GetByIdAsync(id);
        Assert.Equal(PrescriptionStatus.Saved, prescription!.Status);
        Assert.Equal(35m, prescription.TotalAmount); // 2 盒×10 + 诊疗费 15
        Assert.Equal(1, _unitOfWork.CommitCount);
    }

    [Fact]
    public async Task Save_WithAllergyBlocker_ShouldThrow_AndAllowOverride()
    {
        var patient = await _patients.GetByIdAsync(PatientId);
        patient!.Allergies = "青霉素";
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊", contraindicationTags: "青霉素类");
        AddStock(drug.Id, 100, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SavePrescriptionAsync(id));
        Assert.Contains("过敏史拦截", ex.Message);

        var ok = await _service.SavePrescriptionAsync(id, overrideReason: "患者既往耐受，临床评估获益大于风险");

        Assert.True(ok);
        var prescription = await _prescriptions.GetByIdAsync(id);
        Assert.Equal("患者既往耐受，临床评估获益大于风险", prescription!.OverrideReason);
        Assert.Contains(_auditLogs.Active, a => a.Action == "PRESCRIPTION_SAVE_OVERRIDE");
    }

    [Fact]
    public async Task Save_WithChronicTagContraindication_ShouldBlock()
    {
        var patient = await _patients.GetByIdAsync(PatientId);
        patient!.ChronicTags = "高血压,糖尿病";
        var id = await CreateDraftAsync();
        var drug = AddDrug("某禁忌药", contraindicationTags: "糖尿病");
        AddStock(drug.Id, 100, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SavePrescriptionAsync(id));
        Assert.Contains("禁忌症拦截", ex.Message);
    }

    [Fact]
    public async Task Save_WithMajorInteraction_ShouldBlock()
    {
        var id = await CreateDraftAsync();
        var drugA = AddDrug("阿莫西林胶囊");
        var drugB = AddDrug("头孢克洛胶囊", spec: "0.25g×12粒", price: 25m);
        AddStock(drugA.Id, 100, new DateOnly(2027, 1, 1));
        AddStock(drugB.Id, 100, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drugA);
        await AddItemAsync(id, drugB);
        _interactions.Seed(new DrugInteraction
        {
            DrugNameA = "阿莫西林",
            DrugNameB = "头孢克洛",
            Level = DrugInteractionLevel.Major
        });

        var blockers = await _service.GetPrescriptionBlockersAsync(id);
        Assert.Contains(blockers, b => b.Contains("药物相互作用"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SavePrescriptionAsync(id));
    }

    [Fact]
    public async Task Save_WhenStockExpired_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        AddStock(drug.Id, 100, new DateOnly(2026, 1, 1)); // 早于业务今天
        await AddItemAsync(id, drug);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SavePrescriptionAsync(id));
        Assert.Contains("均已过期", ex.Message);
    }

    [Fact]
    public async Task Save_WhenStockInsufficient_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        AddStock(drug.Id, 2, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug, qty: 10m);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SavePrescriptionAsync(id));
        Assert.Contains("库存不足", ex.Message);
    }

    [Fact]
    public async Task Save_WhenAuditFails_ShouldRollback()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        AddStock(drug.Id, 100, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug);

        var service = new PrescriptionService(
            _prescriptions, _items, _drugs, _stocks, _drugOuts, _interactions,
            _patients, _users, _payments, _unitOfWork, _clock,
            new CreatePrescriptionValidator(), new AddPrescriptionItemValidator(),
            _permissionChecker, new RecordingAuditService { ThrowOnLog = true },
            _pdfService, _encryption, _session);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SavePrescriptionAsync(id));
        Assert.Equal(1, _unitOfWork.RollbackCount);
    }

    [Fact]
    public async Task Save_WhenAlreadySaved_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        AddStock(drug.Id, 100, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug);
        await _service.SavePrescriptionAsync(id);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SavePrescriptionAsync(id));
    }

    // ── 审核 ──

    [Fact]
    public async Task Review_WhenSaved_ShouldMoveToReviewed()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        AddStock(drug.Id, 100, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug);
        await _service.SavePrescriptionAsync(id);

        var ok = await _service.ReviewPrescriptionAsync(id, "配伍合理");

        Assert.True(ok);
        Assert.Equal(PrescriptionStatus.Reviewed, (await _prescriptions.GetByIdAsync(id))!.Status);
        Assert.Contains(_auditLogs.Active, a => a.Action == "PRESCRIPTION_REVIEW");
    }

    [Fact]
    public async Task Review_WhenStatusDraft_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ReviewPrescriptionAsync(id, null));
    }

    [Fact]
    public async Task Review_WithOverrideReason_ShouldSkipAllergyCheck()
    {
        var patient = await _patients.GetByIdAsync(PatientId);
        patient!.Allergies = "头孢";
        var id = await CreateDraftAsync();
        var drug = AddDrug("头孢克洛胶囊", contraindicationTags: "头孢类");
        AddStock(drug.Id, 100, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug);
        await _service.SavePrescriptionAsync(id, overrideReason: "临床需要");

        // 有临床覆盖理由时不自动拦截
        Assert.True(await _service.ReviewPrescriptionAsync(id, null));
    }

    // ── 发药 ──

    [Fact]
    public async Task Dispense_ShouldDeductFifoAndWriteOutRecords()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        AddStock(drug.Id, 5, new DateOnly(2026, 12, 31), "B-early");
        AddStock(drug.Id, 20, new DateOnly(2027, 6, 30), "B-late");
        await AddItemAsync(id, drug, qty: 12m);
        var prescription = await _prescriptions.GetByIdAsync(id);
        prescription!.Status = PrescriptionStatus.Paid;

        var ok = await _service.DispensePrescriptionAsync(id);

        Assert.True(ok);
        Assert.Equal(PrescriptionStatus.Dispensed, (await _prescriptions.GetByIdAsync(id))!.Status);
        var outs = _drugOuts.Active.Where(o => o.PrescriptionId == id && !o.IsReversal).ToList();
        Assert.Equal(2, outs.Count);
        Assert.Equal("B-early", outs[0].BatchNo);
        Assert.Equal(5m, outs[0].Qty);
        Assert.Equal(7m, outs[1].Qty);
        Assert.Equal(0m, (await _stocks.GetByIdAsync(1))!.QtyRemaining);
        Assert.Equal(13m, (await _stocks.GetByIdAsync(2))!.QtyRemaining);
    }

    [Fact]
    public async Task Dispense_WhenNotPaid_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        AddStock(drug.Id, 100, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug);
        await _service.SavePrescriptionAsync(id);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DispensePrescriptionAsync(id));
        Assert.Contains("仅「已收费」", ex.Message);
    }

    [Fact]
    public async Task Dispense_WhenAlreadyHasOutRecords_ShouldBeIdempotent()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        AddStock(drug.Id, 100, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug, qty: 6m);
        _drugOuts.Seed(new DrugOut
        {
            PrescriptionId = id,
            DrugId = drug.Id,
            BatchNo = "B1",
            Qty = 6m,
            IsReversal = false
        });
        var prescription = await _prescriptions.GetByIdAsync(id);
        prescription!.Status = PrescriptionStatus.Paid;

        Assert.True(await _service.DispensePrescriptionAsync(id));
        Assert.Equal(100m, (await _stocks.GetByIdAsync(1))!.QtyRemaining);
    }

    [Fact]
    public async Task Dispense_WhenStockInsufficient_ShouldRollback()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        AddStock(drug.Id, 1, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug, qty: 6m);
        var prescription = await _prescriptions.GetByIdAsync(id);
        prescription!.Status = PrescriptionStatus.Paid;

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.DispensePrescriptionAsync(id));
        Assert.Equal(1, _unitOfWork.RollbackCount);
    }

    // ── 作废 ──

    [Fact]
    public async Task Void_ShouldRestoreStockAndCreateReversalPayment()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        AddStock(drug.Id, 100, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug, qty: 12m);
        var prescription = await _prescriptions.GetByIdAsync(id);
        prescription!.Status = PrescriptionStatus.Paid;
        _payments.Seed(new PaymentLog
        {
            PrescriptionId = id,
            Method = PaymentMethod.Cash,
            Amount = 10m,
            OperatorId = DoctorUserId,
            OccurredAt = _clock.Now
        });
        await _service.DispensePrescriptionAsync(id);

        var ok = await _service.VoidPrescriptionAsync(id, "患者拒绝用药");

        Assert.True(ok);
        Assert.Equal(PrescriptionStatus.Voided, (await _prescriptions.GetByIdAsync(id))!.Status);
        Assert.Equal(100m, (await _stocks.GetByIdAsync(1))!.QtyRemaining);
        Assert.Contains(_drugOuts.Active, o => o.PrescriptionId == id && o.IsReversal);
        Assert.Contains(_payments.Active, p => p.PrescriptionId == id && p.IsReversal && p.Amount == 10m);
    }

    [Fact]
    public async Task Void_WithEmptyReason_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => _service.VoidPrescriptionAsync(id, " "));
    }

    [Fact]
    public async Task Void_WhenAlreadyVoided_ShouldThrow()
    {
        var id = await CreateDraftAsync();
        await _service.VoidPrescriptionAsync(id, "录入错误");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.VoidPrescriptionAsync(id, "再次作废"));
    }

    [Fact]
    public async Task Void_WhenStockBatchMissing_ShouldRecreateBatch()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        _items.Seed(new PrescriptionItem
        {
            PrescriptionId = id,
            DrugId = drug.Id,
            DrugName = drug.GenericNameCn,
            Qty = 3m,
            UnitPrice = 10m,
            PackQuantity = 1m,
            Subtotal = 30m
        });
        _drugOuts.Seed(new DrugOut
        {
            PrescriptionId = id,
            DrugId = drug.Id,
            BatchNo = "B-gone",
            Qty = 3m,
            IsReversal = false
        });

        Assert.True(await _service.VoidPrescriptionAsync(id, "批次已清理"));
        var batch = _stocks.Active.Single(s => s.BatchNo == "B-gone");
        Assert.Equal(3m, batch.QtyRemaining);
    }

    // ── AI 预审 ──

    [Fact]
    public async Task AiReview_ShouldSummarizeIssues()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊", contraindicationTags: "青霉素类");
        AddStock(drug.Id, 100, new DateOnly(2027, 1, 1));
        await AddItemAsync(id, drug);
        var patient = await _patients.GetByIdAsync(PatientId);
        patient!.Allergies = "青霉素";

        var text = await _service.GetAiReviewSuggestionsAsync(id);

        Assert.Contains("AI 辅助预审报告", text);
        Assert.Contains("过敏史匹配", text);
        Assert.Contains("建议不予审核通过", text);
    }

    [Fact]
    public async Task AiReview_WhenPrescriptionMissing_ShouldReturnMessage()
    {
        Assert.Equal("处方不存在", await _service.GetAiReviewSuggestionsAsync(404));
    }

    // ── 查询 ──

    [Fact]
    public async Task GetById_ShouldMapPatientDoctorAndItems()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        await AddItemAsync(id, drug, qty: 6m);

        var dto = await _service.GetPrescriptionByIdAsync(id);

        Assert.NotNull(dto);
        Assert.Equal("张三", dto!.PatientName);
        Assert.Equal("陈医生", dto.DoctorName);
        Assert.Single(dto.Items);
        Assert.Equal(12m, dto.Items[0].PackQuantity);
    }

    [Fact]
    public async Task GetById_WhenMissing_ShouldReturnNull()
    {
        Assert.Null(await _service.GetPrescriptionByIdAsync(404));
    }

    [Fact]
    public async Task GetById_WhenNotLoggedIn_ShouldThrow()
    {
        _session.Clear();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.GetPrescriptionByIdAsync(1));
    }

    [Fact]
    public async Task History_ShouldFilterByKeywordAndDate()
    {
        var id1 = await CreateDraftAsync();
        await AddItemAsync(id1, AddDrug("阿莫西林胶囊"));
        var prescription = await _prescriptions.GetByIdAsync(id1);
        prescription!.CreatedAt = new DateTime(2026, 5, 1, 9, 0, 0);

        var id2 = await CreateDraftAsync();
        var p2 = await _prescriptions.GetByIdAsync(id2);
        p2!.CreatedAt = new DateTime(2026, 6, 1, 9, 0, 0);

        var byKeyword = await _service.GetPrescriptionHistoryAsync("2026-00001");
        Assert.Single(byKeyword);
        Assert.Equal(1, byKeyword[0].ItemCount);

        var byPatientName = await _service.GetPrescriptionHistoryAsync("张");
        Assert.Equal(2, byPatientName.Count);

        var byDate = await _service.GetPrescriptionHistoryAsync(
            null, new DateTime(2026, 5, 20), new DateTime(2026, 6, 10));
        Assert.Single(byDate);
        Assert.Equal("2026-00002", byDate[0].NoYearSeq);
    }

    [Fact]
    public async Task Pdf_ShouldGenerateAndPersistPath()
    {
        var id = await CreateDraftAsync();
        var drug = AddDrug("阿莫西林胶囊");
        await AddItemAsync(id, drug);
        var outputDir = Path.Combine(Path.GetTempPath(), "clinic-pdf-tests", Guid.NewGuid().ToString("N"));

        try
        {
            var path = await _service.GeneratePrescriptionPdfAsync(id, outputDir);

            Assert.NotNull(path);
            Assert.EndsWith(".pdf", path);
            Assert.Equal(1, _pdfService.CallCount);
            Assert.Equal("张三", _pdfService.LastData!.PatientName);
            Assert.Equal(path, (await _prescriptions.GetByIdAsync(id))!.PdfPath);
        }
        finally
        {
            if (Directory.Exists(outputDir))
                Directory.Delete(outputDir, recursive: true);
        }
    }

    [Fact]
    public async Task Pdf_WhenPrescriptionMissing_ShouldReturnNull()
    {
        var dir = Path.Combine(Path.GetTempPath(), "clinic-pdf-tests", Guid.NewGuid().ToString("N"));
        Assert.Null(await _service.GeneratePrescriptionPdfAsync(404, dir));
    }
}
