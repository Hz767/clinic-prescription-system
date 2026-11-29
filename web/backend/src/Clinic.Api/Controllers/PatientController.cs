using Clinic.Application.DTOs;
using Clinic.Application.Interfaces;
using Clinic.Application.Validators;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clinic.Api.Controllers;

/// <summary>
/// 患者管理 API：联想搜索 + 建档 + 详情。建档走 Application 服务（含权限与手机号校验）。
/// </summary>
[ApiController]
[Authorize]
[Route("api/patients")]
public class PatientController : ControllerBase
{
    private readonly IPatientService _patients;

    public PatientController(IPatientService patients) => _patients = patients;

    /// <summary>联想搜索：按姓名包含匹配；传入完整手机号时按手机号精确匹配。</summary>
    [HttpGet("search")]
    public async Task<IActionResult> Search([FromQuery] string? keyword, CancellationToken ct)
    {
        var keywordTrim = keyword?.Trim();

        // 完整 11 位手机号优先精确匹配
        if (!string.IsNullOrWhiteSpace(keywordTrim)
            && keywordTrim.Length >= 11
            && keywordTrim[0] == '1'
            && keywordTrim.All(char.IsDigit))
        {
            var byPhone = await _patients.FindByPhoneAsync(keywordTrim, ct);
            var list = byPhone is null ? new List<PatientDto>() : new List<PatientDto> { byPhone };
            return Ok(list);
        }

        if (string.IsNullOrWhiteSpace(keywordTrim))
            return Ok(new List<PatientDto>());

        var byName = await _patients.SearchByNameAsync(keywordTrim, ct);
        return Ok(byName);
    }

    [HttpGet()]
    public async Task<IActionResult> GetAll(CancellationToken ct)
        => Ok(await _patients.GetAllPatientsAsync(ct));

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        var patient = await _patients.GetPatientByIdAsync(id, ct);
        return patient is null ? NotFound(new { Message = "患者不存在" }) : Ok(patient);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreatePatientRequest request, CancellationToken ct)
    {
        try
        {
            var id = await _patients.CreatePatientAsync(
                request.Name, request.Gender, request.Dob, request.Phone,
                request.Allergies, request.History, request.ChronicTags,
                ct: ct);
            var created = await _patients.GetPatientByIdAsync(id, ct);
            return Ok(created);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { Message = ex.Message });
        }
        catch (FluentValidation.ValidationException ex)
        {
            return BadRequest(new { Message = ex.Message, Errors = ex.Errors });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { Message = ex.Message });
        }
    }
}