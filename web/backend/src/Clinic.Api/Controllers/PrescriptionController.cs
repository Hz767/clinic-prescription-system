using Clinic.Application.DTOs;
using Clinic.Application.Interfaces;
using Clinic.Application.Validators;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clinic.Api.Controllers;

/// <summary>
/// 处方开具 API。全流程：创建草稿 → 添加药品明细 → 阻断项（过敏/交互/库存）检查 → 保存。
/// 金额重算、≤5 药品、处方时限、过敏告警均由内核 PrescriptionService 保证。
/// </summary>
[ApiController]
[Authorize]
[Route("api/prescriptions")]
public class PrescriptionController : ControllerBase
{
    private readonly IPrescriptionService _prescriptions;
    private readonly IUserSession _session;
    private readonly IHostEnvironment _env;

    public PrescriptionController(IPrescriptionService prescriptions, IUserSession session, IHostEnvironment env)
    {
        _prescriptions = prescriptions;
        _session = session;
        _env = env;
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreatePrescriptionApiRequest request, CancellationToken ct)
    {
        if (_session.UserId is not { } doctorId)
            return Unauthorized(new { Message = "未登录或登录已过期" });

        // 诊疗费：0~10000 元，按分四舍五入；总金额由内核重算（药品 + 诊疗费）
        if (request.ConsultationFee < 0m || request.ConsultationFee > 10000m)
            return BadRequest(new { Message = "诊疗费应在 0~10000 元之间" });
        var consultationFee = Math.Round(request.ConsultationFee, 2, MidpointRounding.AwayFromZero);

        try
        {
            var id = await _prescriptions.CreatePrescriptionAsync(
                request.PatientId, doctorId,
                request.ChiefComplaint, request.DiagnosisText, request.DiagnosisCode,
                request.PrescriptionType, request.ExtendedReason,
                request.Weight, request.Temperature, request.SystolicBP, request.DiastolicBP, request.HeartRate,
                consultationFee: consultationFee, ct: ct);
            return Ok(await _prescriptions.GetPrescriptionByIdAsync(id, ct));
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (ValidationException ex) { return BadRequest(new { Message = ex.Message, Errors = ex.Errors }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }

    [HttpGet("history")]
    public async Task<IActionResult> History([FromQuery] string? keyword, [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate, CancellationToken ct)
        => Ok(await _prescriptions.GetPrescriptionHistoryAsync(keyword, fromDate, toDate, ct));

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        var dto = await _prescriptions.GetPrescriptionByIdAsync(id, ct);
        return dto is null ? NotFound(new { Message = "处方不存在" }) : Ok(dto);
    }

    [HttpGet("{id:long}/blockers")]
    public async Task<IActionResult> Blockers(long id, CancellationToken ct)
        => Ok(await _prescriptions.GetPrescriptionBlockersAsync(id, ct));

    [HttpPost("{id:long}/items")]
    public async Task<IActionResult> AddItem(long id, [FromBody] AddPrescriptionItemRequest request, CancellationToken ct)
    {
        try
        {
            await _prescriptions.AddPrescriptionItemAsync(
                id, request.DrugId, request.Dose, request.DoseUnit,
                request.Frequency, request.Route, request.DurationDays, request.Qty, ct);
            return Ok(await _prescriptions.GetPrescriptionByIdAsync(id, ct));
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (ValidationException ex) { return BadRequest(new { Message = ex.Message, Errors = ex.Errors }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }

    [HttpDelete("{id:long}/items/{itemId:long}")]
    public async Task<IActionResult> RemoveItem(long id, long itemId, CancellationToken ct)
    {
        try
        {
            await _prescriptions.RemovePrescriptionItemAsync(id, itemId, ct);
            return Ok(await _prescriptions.GetPrescriptionByIdAsync(id, ct));
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }

    [HttpPost("{id:long}/save")]
    public async Task<IActionResult> Save(long id, [FromBody] SavePrescriptionRequest? request, CancellationToken ct)
    {
        try
        {
            await _prescriptions.SavePrescriptionAsync(id, request?.OverrideReason, ct);
            return Ok(new { Success = true });
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (ValidationException ex) { return BadRequest(new { Message = ex.Message, Errors = ex.Errors }); }
        catch (InvalidOperationException ex)
        {
            // 过敏/交互/库存等阻断项：前端应提示医生并可携带 overrideReason 重试
            return Conflict(new { Message = ex.Message });
        }
    }

    [HttpPost("{id:long}/review")]
    public async Task<IActionResult> Review(long id, [FromBody] ReviewRequest? request, CancellationToken ct)
    {
        try
        {
            await _prescriptions.ReviewPrescriptionAsync(id, request?.ReviewNote, ct);
            return Ok(new { Success = true });
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (ValidationException ex) { return BadRequest(new { Message = ex.Message, Errors = ex.Errors }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }

    [HttpPost("{id:long}/dispense")]
    public async Task<IActionResult> Dispense(long id, CancellationToken ct)
    {
        try
        {
            var ok = await _prescriptions.DispensePrescriptionAsync(id, ct);
            return ok ? Ok(new { Success = true }) : Conflict(new { Message = "处方无法发药，请检查状态或库存" });
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }

    /// <summary>
    /// 作废处方（医生）。草稿/已保存/已审核/已收费/已发药均可作废：
    /// 内核在同一事务内回退库存、已收费的生成冲正退款流水，并记审计日志。
    /// </summary>
    [HttpPost("{id:long}/void")]
    public async Task<IActionResult> Void(long id, [FromBody] VoidRequest? request, CancellationToken ct)
    {
        try
        {
            var ok = await _prescriptions.VoidPrescriptionAsync(
                id, (request?.Reason ?? string.Empty).Trim(), ct);
            return ok ? Ok(new { Success = true }) : NotFound(new { Message = "处方不存在" });
        }
        catch (ArgumentException ex) { return BadRequest(new { Message = ex.Message }); }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (ValidationException ex) { return BadRequest(new { Message = ex.Message, Errors = ex.Errors }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }

    /// <summary>生成处方 PDF。生成后通过 <see cref="DownloadPdf"/> 以登录态流式下载。</summary>
    [HttpPost("{id:long}/pdf")]
    public async Task<IActionResult> GeneratePdf(long id, CancellationToken ct)
    {
        try
        {
            var pdfDir = Path.Combine(_env.ContentRootPath, "wwwroot", "pdf");
            Directory.CreateDirectory(pdfDir);
            var path = await _prescriptions.GeneratePrescriptionPdfAsync(id, pdfDir, ct);
            if (string.IsNullOrEmpty(path))
                return NotFound(new { Message = "处方不存在或无法生成 PDF" });

            var fileName = Path.GetFileName(path);
            // 返回受保护下载地址：PDF 含患者隐私，不做匿名静态文件暴露
            return Ok(new { Url = $"/api/prescriptions/{id}/pdf/file", FileName = fileName });
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (ValidationException ex) { return BadRequest(new { Message = ex.Message, Errors = ex.Errors }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }

    /// <summary>下载已生成的处方 PDF（需登录，直接返回文件流）。</summary>
    [HttpGet("{id:long}/pdf/file")]
    public async Task<IActionResult> DownloadPdf(long id, CancellationToken ct)
    {
        try
        {
            var dto = await _prescriptions.GetPrescriptionByIdAsync(id, ct);
            if (dto is null)
                return NotFound(new { Message = "处方不存在" });

            var filePath = Path.Combine(_env.ContentRootPath, "wwwroot", "pdf", $"{dto.NoYearSeq}.pdf");
            if (!System.IO.File.Exists(filePath))
                return NotFound(new { Message = "PDF 尚未生成，请先执行生成操作" });

            return PhysicalFile(filePath, "application/pdf", $"{dto.NoYearSeq}.pdf");
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }

    public sealed record SavePrescriptionRequest(string? OverrideReason);
    public sealed record ReviewRequest(string? ReviewNote);
    public sealed record VoidRequest(string? Reason);

    /// <summary>创建处方请求（含诊疗费与本次就诊体征）</summary>
    public sealed record CreatePrescriptionApiRequest(
        long PatientId, string? ChiefComplaint, string DiagnosisText,
        string? DiagnosisCode, int PrescriptionType, string? ExtendedReason,
        decimal ConsultationFee = 0m,
        decimal? Weight = null, decimal? Temperature = null,
        int? SystolicBP = null, int? DiastolicBP = null, int? HeartRate = null);
}