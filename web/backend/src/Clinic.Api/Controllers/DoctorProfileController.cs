using Clinic.Application.Interfaces;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clinic.Api.Controllers;

/// <summary>
/// 当前登录医生的个人档案 API。查看 / 更新（复用内核 IDoctorProfileService，
/// 数据落 PostgreSQL DoctorProfile 表，仅允许操作当前 JWT 用户自己的档案）。
/// </summary>
[ApiController]
[Authorize]
[Route("api/doctor/profile")]
public class DoctorProfileController : ControllerBase
{
    private readonly IDoctorProfileService _doctors;
    private readonly IUserSession _session;

    public DoctorProfileController(IDoctorProfileService doctors, IUserSession session)
    {
        _doctors = doctors;
        _session = session;
    }

    /// <summary>查看当前医生的档案</summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var userId = _session.UserId;
        if (!userId.HasValue)
            return Unauthorized(new { Message = "未登录或登录已过期" });
        var profile = await _doctors.GetByUserIdAsync(userId.Value, ct);
        if (profile == null)
            return NotFound(new { Message = "未找到医生档案，请联系管理员开通医生身份" });
        return Ok(profile);
    }

    /// <summary>更新当前医生的档案基本信息（仅医师可用）</summary>
    [HttpPut]
    public async Task<IActionResult> Update([FromBody] DoctorProfileUpdateDto update, CancellationToken ct)
    {
        var userId = _session.UserId;
        if (!userId.HasValue)
            return Unauthorized(new { Message = "未登录或登录已过期" });
        try
        {
            var ok = await _doctors.UpdateProfileAsync(userId.Value, update, ct);
            return ok ? Ok(new { Success = true }) : NotFound(new { Message = "未找到医生档案" });
        }
        catch (UnauthorizedAccessException ex) { return Unauthorized(new { Message = ex.Message }); }
        catch (ValidationException ex) { return BadRequest(new { Message = ex.Message, Errors = ex.Errors }); }
        catch (InvalidOperationException ex) { return Conflict(new { Message = ex.Message }); }
    }
}