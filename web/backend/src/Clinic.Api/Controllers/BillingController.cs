using Clinic.Application.Interfaces;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clinic.Api.Controllers;

/// <summary>
/// 收费结算 API。收费、退费、收费流水、日报表、药品销量排行。
/// 操作人统一取当前登录用户（JWT），收费/退费金额与处方金额强一致由内核保证。
/// </summary>
[ApiController]
[Authorize]
[Route("api/billing")]
public class BillingController : ControllerBase
{
    private readonly IBillingService _billing;
    private readonly IUserSession _session;

    public BillingController(IBillingService billing, IUserSession session)
    {
        _billing = billing;
        _session = session;
    }

    /// <summary>收费：仅「已审核」处方可收费，金额必须与处方金额一致</summary>
    [HttpPost("prescriptions/{prescriptionId:long}/charge")]
    public async Task<IActionResult> Charge(long prescriptionId, [FromBody] ChargeRequest request, CancellationToken ct)
    {
        try
        {
            var id = await _billing.RecordPaymentAsync(
                prescriptionId, request.Method, request.Amount,
                OperatorId, request.PosSerialNo, request.Note, ct);
            return Ok(new { PaymentId = id });
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (ValidationException ex) { return BadRequest(new { Message = ex.Message, Errors = ex.Errors }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }

    /// <summary>退费：仅「已收费」处方可退费，冲正流水 + 恢复库存 + 处方作废</summary>
    [HttpPost("prescriptions/{prescriptionId:long}/refund")]
    public async Task<IActionResult> Refund(long prescriptionId, [FromBody] RefundRequest? request, CancellationToken ct)
    {
        try
        {
            await _billing.RefundAsync(prescriptionId, OperatorId, request?.Reason, ct);
            return Ok(new { Success = true });
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (ValidationException ex) { return BadRequest(new { Message = ex.Message, Errors = ex.Errors }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }

    /// <summary>收费流水（可按日期范围筛选，退费冲正记录含 IsReversal=true）</summary>
    [HttpGet("payments")]
    public async Task<IActionResult> Payments(
        [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate, CancellationToken ct)
        => Ok(await _billing.GetPaymentHistoryAsync(fromDate, toDate, ct));

    /// <summary>日结报表（有效收费 = 非冲正 - 冲正）</summary>
    [HttpGet("reports/daily")]
    public async Task<IActionResult> DailyReport([FromQuery] DateTime date, CancellationToken ct)
        => Ok(await _billing.GetDailyReportAsync(date, ct));

    /// <summary>药品销量排行（成交口径：已收/已发药处方，按销量降序前 N）</summary>
    [HttpGet("reports/top-drugs")]
    public async Task<IActionResult> TopDrugs(
        CancellationToken ct, [FromQuery] DateTime fromDate, [FromQuery] DateTime toDate,
        [FromQuery] int topN = 10)
        => Ok(await _billing.GetTopDrugSalesAsync(fromDate, toDate, topN, ct));

    private long OperatorId => _session.UserId ?? throw new UnauthorizedAccessException("未登录或登录已过期");

    public sealed record ChargeRequest(int Method, decimal Amount, string? PosSerialNo, string? Note);
    public sealed record RefundRequest(string? Reason);
}