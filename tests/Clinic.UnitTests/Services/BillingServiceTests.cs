using Clinic.Application.Services;
using Clinic.Application.Session;
using Clinic.Application.Validators;
using Clinic.Domain.Entities;
using Clinic.Shared.Enums;
using Clinic.UnitTests.Support;
using FluentValidation;

namespace Clinic.UnitTests.Services;

/// <summary>收费结算服务测试：收费状态机、金额校验、幂等、退费冲正与日报聚合。</summary>
public class BillingServiceTests
{
    private const long OperatorId = 1;

    private readonly FakeRepository<PaymentLog> _payments = new();
    private readonly FakeRepository<Prescription> _prescriptions = new();
    private readonly FakeRepository<DrugOut> _drugOuts = new();
    private readonly FakeRepository<DrugStock> _stocks = new();
    private readonly FakeRepository<PrescriptionItem> _items = new();
    private readonly FakeRepository<DrugMaster> _drugs = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FixedClock _clock = new();
    private readonly UserSession _session = new();
    private readonly RecordingAuditService _audit = new();
    private readonly BillingService _service;

    public BillingServiceTests()
    {
        _session.SetAuthenticated(OperatorId, "admin", "陈医生", UserRole.Doctor);
        _service = new BillingService(
            _payments, _prescriptions, _drugOuts, _stocks, _items, _drugs,
            _unitOfWork, _clock, new RecordPaymentValidator(),
            new PermissionChecker(_session), _audit, _session);
    }

    private Prescription AddPrescription(PrescriptionStatus status, decimal total = 35m, string no = "2026-00001")
    {
        return _prescriptions.Seed(new Prescription
        {
            NoYearSeq = no,
            PatientId = 1,
            DoctorId = OperatorId,
            DiagnosisText = "上呼吸道感染",
            Status = status,
            TotalAmount = total,
            CreatedAt = _clock.Now
        });
    }

    [Fact]
    public async Task RecordPayment_ShouldMarkPaidAndAudit()
    {
        var prescription = AddPrescription(PrescriptionStatus.Reviewed);

        var id = await _service.RecordPaymentAsync(
            prescription.Id, (int)PaymentMethod.Cash, 35m, OperatorId, null, "现金收款");

        Assert.True(id > 0);
        Assert.Equal(PrescriptionStatus.Paid, (await _prescriptions.GetByIdAsync(prescription.Id))!.Status);
        Assert.Single(_payments.Active);
        Assert.Contains(_audit.Entries, e => e.Action == "PAYMENT_RECORD");
        Assert.Equal(1, _unitOfWork.CommitCount);
    }

    [Fact]
    public async Task RecordPayment_WithOtherOperator_ShouldThrowUnauthorized()
    {
        var prescription = AddPrescription(PrescriptionStatus.Reviewed);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.RecordPaymentAsync(prescription.Id, 0, 35m, 99, null, null));
    }

    [Fact]
    public async Task RecordPayment_WithMismatchedAmount_ShouldThrow()
    {
        var prescription = AddPrescription(PrescriptionStatus.Reviewed);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordPaymentAsync(prescription.Id, 0, 30m, OperatorId, null, null));
        Assert.Contains("不一致", ex.Message);
    }

    [Theory]
    [InlineData(PrescriptionStatus.Saved, "尚未经药师审核")]
    [InlineData(PrescriptionStatus.Paid, "已收费")]
    [InlineData(PrescriptionStatus.Dispensed, "已发药")]
    [InlineData(PrescriptionStatus.Voided, "已作废")]
    public async Task RecordPayment_WithInvalidStatus_ShouldThrow(PrescriptionStatus status, string expected)
    {
        var prescription = AddPrescription(status);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordPaymentAsync(prescription.Id, 0, 35m, OperatorId, null, null));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public async Task RecordPayment_WhenAlreadyPaidTwice_ShouldThrow()
    {
        var prescription = AddPrescription(PrescriptionStatus.Reviewed);
        await _service.RecordPaymentAsync(prescription.Id, 0, 35m, OperatorId, null, null);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordPaymentAsync(prescription.Id, 0, 35m, OperatorId, null, null));
        Assert.Contains("已收费", ex.Message);
    }

    [Fact]
    public async Task RecordPayment_PosWithoutSerial_ShouldThrowValidation()
    {
        var prescription = AddPrescription(PrescriptionStatus.Reviewed);

        await Assert.ThrowsAsync<ValidationException>(() =>
            _service.RecordPaymentAsync(prescription.Id, (int)PaymentMethod.Pos, 35m, OperatorId, null, null));
    }

    [Fact]
    public async Task RecordPayment_WhenPrescriptionMissing_ShouldThrow()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordPaymentAsync(404, 0, 35m, OperatorId, null, null));
    }

    [Fact]
    public async Task Refund_ShouldReversalPaymentAndRestoreStock()
    {
        var prescription = AddPrescription(PrescriptionStatus.Paid);
        _payments.Seed(new PaymentLog
        {
            PrescriptionId = prescription.Id,
            Method = PaymentMethod.Cash,
            Amount = 35m,
            OccurredAt = _clock.Now,
            OperatorId = OperatorId
        });
        _drugOuts.Seed(new DrugOut
        {
            PrescriptionId = prescription.Id,
            DrugId = 7,
            BatchNo = "B-old",
            Qty = 12m,
            IsReversal = false
        });

        await _service.RefundAsync(prescription.Id, OperatorId, "患者要求退费");

        Assert.Equal(PrescriptionStatus.Voided, (await _prescriptions.GetByIdAsync(prescription.Id))!.Status);
        Assert.Contains(_payments.Active, p => p.IsReversal && p.Amount == 35m && p.Note!.Contains("患者要求退费"));
        Assert.Contains(_drugOuts.Active, o => o.IsReversal && o.BatchNo == "B-old");
        Assert.Equal(12m, _stocks.Active.Single(s => s.BatchNo == "B-old").QtyRemaining);
        Assert.Contains(_audit.Entries, e => e.Action == "PAYMENT_REFUND");
    }

    [Fact]
    public async Task Refund_WhenNotPaid_ShouldThrow()
    {
        var prescription = AddPrescription(PrescriptionStatus.Reviewed);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RefundAsync(prescription.Id, OperatorId, "退费"));
    }

    [Fact]
    public async Task Refund_WhenAlreadyRefunded_ShouldThrow()
    {
        var prescription = AddPrescription(PrescriptionStatus.Paid);
        _payments.Seed(new PaymentLog
        {
            PrescriptionId = prescription.Id,
            Method = PaymentMethod.Cash,
            Amount = 35m,
            OccurredAt = _clock.Now,
            OperatorId = OperatorId,
            IsReversal = true
        });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RefundAsync(prescription.Id, OperatorId, "退费"));
        Assert.Contains("已退费", ex.Message);
    }

    [Fact]
    public async Task DailyReport_ShouldNetReversals()
    {
        var day = new DateTime(2026, 6, 1);
        var p1 = AddPrescription(PrescriptionStatus.Paid, 100m, "2026-00001");
        var p2 = AddPrescription(PrescriptionStatus.Paid, 50m, "2026-00002");

        _payments.Seed(new PaymentLog { PrescriptionId = p1.Id, Method = PaymentMethod.Cash, Amount = 100m, OccurredAt = day.AddHours(9) });
        _payments.Seed(new PaymentLog { PrescriptionId = p2.Id, Method = PaymentMethod.Pos, Amount = 50m, OccurredAt = day.AddHours(10) });
        _payments.Seed(new PaymentLog { PrescriptionId = p1.Id, Method = PaymentMethod.Cash, Amount = 20m, OccurredAt = day.AddHours(11), IsReversal = true });

        var report = await _service.GetDailyReportAsync(day);

        Assert.NotNull(report);
        Assert.Equal(2, report!.PrescriptionCount);
        Assert.Equal(130m, report.TotalAmount);
        Assert.Equal(80m, report.CashAmount);
        Assert.Equal(50m, report.PosAmount);
    }

    [Fact]
    public async Task DailyReport_WhenNoPayments_ShouldReturnZeros()
    {
        var report = await _service.GetDailyReportAsync(new DateTime(2026, 1, 1));

        Assert.NotNull(report);
        Assert.Equal(0m, report!.TotalAmount);
        Assert.Equal(0, report.PrescriptionCount);
    }

    [Fact]
    public async Task PaymentHistory_ShouldFilterByDate()
    {
        var p = AddPrescription(PrescriptionStatus.Paid);
        _payments.Seed(new PaymentLog
        {
            PrescriptionId = p.Id,
            Method = PaymentMethod.Pos,
            Amount = 35m,
            OccurredAt = new DateTime(2026, 5, 1, 9, 0, 0),
            OperatorId = OperatorId,
            PosSerialNo = "POS-1"
        });

        var inRange = await _service.GetPaymentHistoryAsync(
            new DateTime(2026, 4, 1), new DateTime(2026, 5, 31));
        Assert.Single(inRange);
        Assert.Equal("2026-00001", inRange[0].PrescriptionNo);
        Assert.Equal("POS", inRange[0].MethodText);

        var outOfRange = await _service.GetPaymentHistoryAsync(
            new DateTime(2026, 6, 1), new DateTime(2026, 6, 2));
        Assert.Empty(outOfRange);
    }

    [Fact]
    public async Task TopDrugSales_ShouldAggregatePaidPrescriptions()
    {
        var drug = _drugs.Seed(new DrugMaster { GenericNameCn = "阿莫西林胶囊", Spec = "12粒" });
        var p1 = AddPrescription(PrescriptionStatus.Paid);
        var p2 = AddPrescription(PrescriptionStatus.Dispensed);
        var draft = AddPrescription(PrescriptionStatus.Draft);
        p1.CreatedAt = new DateTime(2026, 6, 1, 9, 0, 0);
        p2.CreatedAt = new DateTime(2026, 6, 1, 10, 0, 0);
        draft.CreatedAt = new DateTime(2026, 6, 1, 11, 0, 0);

        _items.Seed(new PrescriptionItem { PrescriptionId = p1.Id, DrugId = drug.Id, DrugName = drug.GenericNameCn, Qty = 12m, Subtotal = 10m });
        _items.Seed(new PrescriptionItem { PrescriptionId = p2.Id, DrugId = drug.Id, DrugName = drug.GenericNameCn, Qty = 6m, Subtotal = 10m });
        _items.Seed(new PrescriptionItem { PrescriptionId = draft.Id, DrugId = drug.Id, DrugName = drug.GenericNameCn, Qty = 100m, Subtotal = 1000m });

        var sales = await _service.GetTopDrugSalesAsync(new DateTime(2026, 6, 1), new DateTime(2026, 6, 1));

        var row = Assert.Single(sales);
        Assert.Equal(18m, row.Quantity);
        Assert.Equal(20m, row.Amount);
    }
}
