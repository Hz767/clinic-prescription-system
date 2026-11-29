using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Clinic.Api.Services;
using Clinic.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clinic.Api.Controllers;

/// <summary>
/// 医生个性化偏好 API（Web 多人环境按当前登录用户隔离）。
/// GET / PUT /api/personality 整体读写偏好文档（默认用药 / 快捷词 / 药品套餐 / 处方模板）。
/// 属于医生个人界面配置，不入业务事务、不影响账务与库存。
/// </summary>
[ApiController]
[Authorize]
[Route("api/personality")]
public class PersonalityController : ControllerBase
{
    private readonly DoctorPreferenceStore _store;
    private readonly IUserSession _session;

    public PersonalityController(DoctorPreferenceStore store, IUserSession session)
    {
        _store = store;
        _session = session;
    }

    /// <summary>读取当前医生的个性化偏好（已含默认结构）</summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var json = await _store.GetAsync(OperatorId, ct);
        return Content(json, "application/json");
    }

    /// <summary>整体保存当前医生的个性化偏好</summary>
    [HttpPut]
    public async Task<IActionResult> Put([FromBody] JsonElement body, CancellationToken ct)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return BadRequest(new { Message = "偏好数据必须为 JSON 对象" });
        await _store.SaveAsync(OperatorId, body.GetRawText(), ct);
        return Ok(new { Success = true });
    }

    private long OperatorId => _session.UserId ?? throw new UnauthorizedAccessException("未登录或登录已过期");
}