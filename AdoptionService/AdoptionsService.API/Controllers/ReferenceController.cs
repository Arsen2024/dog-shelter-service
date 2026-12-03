using AdoptionsService.Application.DTOs;
using AdoptionsService.Application.Services;
using Microsoft.AspNetCore.Mvc;

namespace AdoptionsService.API.Controllers;

[ApiController]
[Route("api")]
public class ReferenceController(IReferenceService service, IConfiguration configuration) : ControllerBase
{
    [HttpGet("requirements")]
    public async Task<ActionResult<List<RequirementDto>>> GetRequirements(CancellationToken ct) =>
        Ok(await service.GetRequirementsAsync(ct));

    /// <summary>Локальна копія собак із Каталогу.</summary>
    [HttpGet("dogs")]
    public async Task<ActionResult<List<DogDto>>> GetDogs([FromQuery] string? status, CancellationToken ct) =>
        Ok(await service.GetDogsAsync(status, ct));

    /// <summary>Імітація події DogUpdated із DogsService.</summary>
    [HttpPut("internal/dogs/{id:guid}")]
    public async Task<IActionResult> SyncDog(Guid id, [FromBody] SyncDogDto dto, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(configuration.GetConnectionString("messaging")))
            return NotFound();
        await service.SyncDogAsync(id, dto, ct);
        return NoContent();
    }
}
