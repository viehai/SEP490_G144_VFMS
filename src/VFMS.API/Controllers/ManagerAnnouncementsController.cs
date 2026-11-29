using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VFMS.API.Extensions;
using VFMS.Application.Interfaces;
using VFMS.Contracts.Announcements;
using VFMS.Domain.Enums;

namespace VFMS.API.Controllers;

/// <summary>UC 6.2 Manage Gym Announcements. GBR-22: only Manager and Admin publish.</summary>
[ApiController]
[Route("api/manager/announcements")]
[Authorize(Roles = $"{nameof(UserRole.Manager)},{nameof(UserRole.Admin)}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ManagerAnnouncementsController(IAnnouncementService service) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<AnnouncementResponse>), 200)]
    public async Task<IActionResult> List(CancellationToken ct) => this.ToActionResult(await service.ListAsync(ct));

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(AnnouncementResponse), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Get(int id, CancellationToken ct) => this.ToActionResult(await service.GetAsync(id, ct));

    [HttpPost]
    [ProducesResponseType(typeof(AnnouncementResponse), 201)]
    [ProducesResponseType(400)]
    [ProducesResponseType(409)]
    public async Task<IActionResult> Create([FromBody] AnnouncementRequest request, CancellationToken ct) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await service.CreateAsync(request, userId, IpAddress, ct)) : Unauthorized();

    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(AnnouncementResponse), 200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(404)]
    [ProducesResponseType(409)]
    public async Task<IActionResult> Update(int id, [FromBody] AnnouncementRequest request, CancellationToken ct) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await service.UpdateAsync(id, request, userId, IpAddress, ct)) : Unauthorized();

    [HttpPost("{id:int}/archive")]
    [ProducesResponseType(typeof(AnnouncementResponse), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Archive(int id, CancellationToken ct) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await service.ArchiveAsync(id, userId, IpAddress, ct)) : Unauthorized();

    private string? IpAddress => HttpContext.Connection.RemoteIpAddress?.ToString();
}
