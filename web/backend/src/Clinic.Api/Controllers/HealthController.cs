using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clinic.Api.Controllers;

[ApiController]
[Route("api/health")]
public class HealthController : ControllerBase
{
    [HttpGet]
    [AllowAnonymous]
    public IActionResult Get()
    {
        return Ok(new
        {
            Status = "ok",
            Service = "clinic-api",
            TimestampUtc = DateTime.UtcNow,
        });
    }

    [HttpGet("ping")]
    [Authorize]
    public IActionResult Ping()
    {
        return Ok(new
        {
            Message = "pong",
            User = User.Identity?.Name,
        });
    }
}