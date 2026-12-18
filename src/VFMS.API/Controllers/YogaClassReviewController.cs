using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VFMS.API.Extensions;
using VFMS.Application.Interfaces;
using VFMS.Contracts.Yoga;

namespace VFMS.API.Controllers;

/// <summary>UC-91: the public yoga class page and member reviews (GBR-148).</summary>
[ApiController]
[Route("api/yoga/classes/{classId:int}")]
[Produces("application/json")]
public sealed class YogaClassReviewController : ControllerBase
{
    private const string Member = "Member,PT";
    private readonly IYogaClassReviewService _service;

    public YogaClassReviewController(IYogaClassReviewService service) => _service = service;

    /// <summary>Class details, upcoming sessions and reviews. A signed-in member also gets their own review and whether they may review.</summary>
    [HttpGet("details")]
    [AllowAnonymous]
    public async Task<IActionResult> GetDetails(int classId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _service.GetDetailAsync(
            classId, (User.IsInRole("Member") || User.IsInRole("PT")) ? User.GetUserId() : null, cancellationToken));

    /// <summary>Creates (201) or replaces (200) the signed-in member's review.</summary>
    [HttpPut("my-review")]
    [Authorize(Roles = Member)]
    public async Task<IActionResult> SaveMyReview(int classId, [FromBody] YogaClassReviewRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.SaveMyReviewAsync(classId, userId, request, cancellationToken))
            : Unauthorized();

    /// <summary>All yoga class reviews for the Manager/Staff feedback page (/manager/feedback, type Lớp yoga).</summary>
    [HttpGet("~/api/yoga/reviews")]
    [Authorize(Roles = "Manager,Staff")]
    public async Task<IActionResult> ListForManagement([FromQuery] YogaClassReviewListRequest request, CancellationToken cancellationToken) =>
        this.ToActionResult(await _service.ListForManagementAsync(request, cancellationToken));

    [HttpDelete("my-review")]
    [Authorize(Roles = Member)]
    public async Task<IActionResult> DeleteMyReview(int classId, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.DeleteMyReviewAsync(classId, userId, cancellationToken))
            : Unauthorized();
}
