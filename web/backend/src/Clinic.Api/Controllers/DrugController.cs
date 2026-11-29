using Clinic.Application.DTOs;
using Clinic.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Clinic.Api.Controllers;

/// <summary>
/// 药品目录 API。检索内置库存状态（AvailableQty / IsLowStock）。
/// </summary>
[ApiController]
[Authorize]
[Route("api/drugs")]
public class DrugController : ControllerBase
{
    private readonly IInventoryService _inventory;

    public DrugController(IInventoryService inventory) => _inventory = inventory;

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
        => Ok(await _inventory.GetAllDrugsAsync(ct));
}