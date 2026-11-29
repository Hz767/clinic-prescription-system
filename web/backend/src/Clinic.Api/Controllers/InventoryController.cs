using Clinic.Application.Interfaces;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clinic.Api.Controllers;

/// <summary>
/// 药品进销存 API。库存汇总、入库、手动出库、批次明细、效期预警、入库记录。
/// 操作人统一取当前登录用户（JWT），不信任前端传入的 operatorId。
/// </summary>
[ApiController]
[Authorize]
[Route("api/inventory")]
public class InventoryController : ControllerBase
{
    private readonly IInventoryService _inventory;
    private readonly IUserSession _session;

    public InventoryController(IInventoryService inventory, IUserSession session)
    {
        _inventory = inventory;
        _session = session;
    }

    /// <summary>库存总览（全部药品库存汇总）</summary>
    [HttpGet("stock")]
    public async Task<IActionResult> GetStockSummary(CancellationToken ct)
        => Ok(await _inventory.GetAllStockSummaryAsync(ct));

    /// <summary>入库（生成/追加库存批次）</summary>
    [HttpPost("stock")]
    public async Task<IActionResult> StockIn([FromBody] StockInRequest request, CancellationToken ct)
    {
        try
        {
            // 批号空值交由内核 StockInValidator（NotEmpty）返回 400，避免这里 Trim 触发空引用
            var id = await _inventory.StockInAsync(
                request.DrugId, request.BatchNo?.Trim() ?? string.Empty, request.ExpiryDate,
                request.Qty, request.CostPrice, request.Supplier,
                OperatorId, ct);
            return Ok(new { StockId = id });
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (ValidationException ex) { return BadRequest(new { Message = ex.Message, Errors = ex.Errors }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }

    /// <summary>手动出库（报损/调拨），按 FIFO 扣减库存</summary>
    [HttpPost("stock-out")]
    public async Task<IActionResult> StockOut([FromBody] StockOutRequest request, CancellationToken ct)
    {
        try
        {
            await _inventory.StockOutAsync(request.DrugId, request.Qty, request.Reason, OperatorId, ct);
            return Ok(new { Success = true });
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (ValidationException ex) { return BadRequest(new { Message = ex.Message, Errors = ex.Errors }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }

    /// <summary>指定药品的库存批次明细</summary>
    [HttpGet("stock/{drugId:long}/batches")]
    public async Task<IActionResult> GetBatches(long drugId, CancellationToken ct)
        => Ok(await _inventory.GetStockBatchesAsync(drugId, ct));

    /// <summary>效期预警（临近有效期批次）</summary>
    [HttpGet("expiry")]
    public async Task<IActionResult> GetExpiryAlerts(CancellationToken ct)
        => Ok(await _inventory.GetExpiryAlertsAsync(ct));

    /// <summary>入库流水记录（可按日期范围筛选）</summary>
    [HttpGet("stock-in-history")]
    public async Task<IActionResult> GetStockInHistory(
        [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate, CancellationToken ct)
        => Ok(await _inventory.GetStockInHistoryAsync(fromDate, toDate, ct));

    private long OperatorId => _session.UserId ?? throw new UnauthorizedAccessException("未登录或登录已过期");

    public sealed record StockInRequest(
        long DrugId, string BatchNo, DateOnly ExpiryDate,
        decimal Qty, decimal CostPrice, string? Supplier);

    public sealed record StockOutRequest(long DrugId, int Qty, string Reason);
}