using HealthService.API.Contracts;
using HealthService.Application.Commands;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace HealthService.API.Controllers;

[ApiController]
[Route("api/internal")]
public class InternalController(ISender sender, IConfiguration configuration) : ControllerBase
{
    /// <summary>Імітація події DogUpdated із DogsService: оновлює денормалізоване dogName.</summary>
    [HttpPut("dogs/{dogId:guid}/name")]
    public async Task<IActionResult> Rename(Guid dogId, [FromBody] RenameDogRequest request, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(configuration.GetConnectionString("messaging")))
            return NotFound();
        await sender.Send(new RenameDogCommand(dogId, request.Name), ct);
        return NoContent();
    }
}
