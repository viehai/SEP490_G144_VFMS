using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VFMS.API.Extensions;
using VFMS.Application.Interfaces;
using VFMS.Contracts.Announcements;
using VFMS.Domain.Enums;

namespace VFMS.API.Controllers;

/// <summary>UC 6.3 View Gym Announcements: guests and every signed-in role. The audience filter follows the caller's login roles.</summary>
[ApiController]
[Route("api/announcements")]
[AllowAnonymous]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AnnouncementsController(IAnnouncementService service) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(AnnouncementFeedResponse), 200)]
    public async Task<IActionResult> Feed(CancellationToken ct) => this.ToActionResult(await service.GetFeedAsync(Audiences(), ct));

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(AnnouncementResponse), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Get(int id, CancellationToken ct) => this.ToActionResult(await service.GetPublicAsync(id, Audiences(), ct));

    private HashSet<AnnouncementAudience> Audiences()
    {
        var audiences = new HashSet<AnnouncementAudience> { AnnouncementAudience.Everyone };
        if (User.IsInRole(nameof(UserRole.Customer))) audiences.Add(AnnouncementAudience.Customers);
        if (User.IsInRole(nameof(UserRole.Member)) || User.IsInRole(nameof(UserRole.PT)) || User.IsInRole("YogaInstructor")) audiences.Add(AnnouncementAudience.Members);
        if (User.IsInRole(nameof(UserRole.Staff)) || User.IsInRole(nameof(UserRole.Manager)) || User.IsInRole(nameof(UserRole.Admin)))
            audiences.Add(AnnouncementAudience.Staff);
        return audiences;
    }
}
