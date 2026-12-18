using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VFMS.API.Extensions;
using VFMS.Application.Services;
using VFMS.Contracts.CheckIn;

namespace VFMS.API.Controllers;

[ApiController]
[Route("api/trainer-gym-access")]
[Authorize(Roles = "Manager")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Produces("application/json")]
public sealed class TrainerGymAccessController(TrainerGymAccessService service) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) =>
        User.GetUserId() is { } manager ? this.ToActionResult(await service.ListAsync(manager, ct)) : Unauthorized();

    [HttpPut("{userId}")]
    public async Task<IActionResult> SetAccess(string userId, SetTrainerGymAccessRequest request, CancellationToken ct) =>
        User.GetUserId() is { } manager
            ? this.ToActionResult(await service.SetAccessAsync(manager, userId, request.Enabled, ct))
            : Unauthorized();

    [HttpPost("{userId}/end-employment")]
    public async Task<IActionResult> EndEmployment(string userId, CancellationToken ct) =>
        User.GetUserId() is { } manager
            ? this.ToActionResult(await service.EndEmploymentAsync(manager, userId, ct))
            : Unauthorized();
}
