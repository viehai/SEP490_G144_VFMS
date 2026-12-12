using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VFMS.API.Extensions;
using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Contracts.Yoga;

namespace VFMS.API.Controllers;

/// <summary>UC-34 Manage Yoga Studios (Manager).</summary>
[ApiController]
[Route("api/yoga/studios")]
[Authorize(Roles = "Manager")]
[Produces("application/json")]
public sealed class YogaStudiosController : ControllerBase
{
    private readonly IYogaStudioService _service;

    public YogaStudiosController(IYogaStudioService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> GetList([FromQuery] bool includeInactive, CancellationToken cancellationToken) =>
        this.ToActionResult(await _service.GetStudiosAsync(includeInactive, cancellationToken));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] YogaStudioRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.CreateAsync(request, userId, ClientIp, cancellationToken))
            : Unauthorized();

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] YogaStudioRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.UpdateAsync(id, request, userId, ClientIp, cancellationToken))
            : Unauthorized();

    [HttpPost("{id:int}/deactivate")]
    public async Task<IActionResult> Deactivate(int id, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.SetActiveAsync(id, false, userId, ClientIp, cancellationToken))
            : Unauthorized();

    [HttpPost("{id:int}/activate")]
    public async Task<IActionResult> Activate(int id, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.SetActiveAsync(id, true, userId, ClientIp, cancellationToken))
            : Unauthorized();

    private string? ClientIp => HttpContext.Connection.RemoteIpAddress?.ToString();
}

/// <summary>
/// UC-35 Manage Yoga Classes and UC-36 Manage Yoga Class Schedules (Manager),
/// UC-37 View Yoga Schedule (public), UC-41 View Assigned Yoga Classes (instructor).
/// </summary>
[ApiController]
[Route("api/yoga")]
[Authorize(Roles = "Manager")]
[Produces("application/json")]
public sealed class YogaClassesController : ControllerBase
{
    private readonly IYogaClassService _service;

    public YogaClassesController(IYogaClassService service) => _service = service;

    [HttpGet("class-types")]
    [AllowAnonymous]
    public async Task<IActionResult> GetClassTypes(CancellationToken cancellationToken) =>
        this.ToActionResult(await _service.GetClassTypesAsync(cancellationToken));

    [HttpPost("class-types")]
    public async Task<IActionResult> CreateClassType([FromBody] YogaClassTypeRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.CreateClassTypeAsync(request, userId, ClientIp, cancellationToken))
            : Unauthorized();

    [HttpPut("class-types/{id:int}")]
    public async Task<IActionResult> UpdateClassType(int id, [FromBody] YogaClassTypeRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.UpdateClassTypeAsync(id, request, userId, ClientIp, cancellationToken))
            : Unauthorized();

    [HttpGet("instructors")]
    [AllowAnonymous]
    public async Task<IActionResult> GetInstructors(CancellationToken cancellationToken) =>
        this.ToActionResult(await _service.GetInstructorsAsync(cancellationToken));

    [HttpGet("classes")]
    public async Task<IActionResult> GetClasses(CancellationToken cancellationToken) =>
        this.ToActionResult(await _service.GetClassesAsync(cancellationToken));

    [HttpGet("classes/{id:int}")]
    public async Task<IActionResult> GetClass(int id, CancellationToken cancellationToken) =>
        this.ToActionResult(await _service.GetClassAsync(id, cancellationToken));

    [HttpPost("classes")]
    public async Task<IActionResult> CreateClass([FromBody] YogaClassRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.CreateClassAsync(request, userId, ClientIp, cancellationToken))
            : Unauthorized();

    [HttpPut("classes/{id:int}")]
    public async Task<IActionResult> UpdateClass(int id, [FromBody] YogaClassRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.UpdateClassAsync(id, request, userId, ClientIp, cancellationToken))
            : Unauthorized();

    [HttpPost("classes/{id:int}/publish")]
    public async Task<IActionResult> PublishClass(int id, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.PublishClassAsync(id, userId, ClientIp, cancellationToken))
            : Unauthorized();

    /// <summary>GBR-149: body = the create-class form as the Manager reviewed it. Creates the next run as a Draft.</summary>
    [HttpPost("classes/{id:int}/reopen")]
    public async Task<IActionResult> ReopenClass(int id, [FromBody] YogaClassRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.ReopenClassAsync(id, request, userId, ClientIp, cancellationToken))
            : Unauthorized();

    [HttpPost("classes/{id:int}/cancel")]
    public async Task<IActionResult> CancelClass(int id, [FromBody] CancelYogaClassRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.CancelClassAsync(id, request, userId, ClientIp, cancellationToken))
            : Unauthorized();

    [HttpGet("classes/{id:int}/sessions")]
    public async Task<IActionResult> GetClassSessions(int id, CancellationToken cancellationToken) =>
        this.ToActionResult(await _service.GetClassSessionsAsync(id, cancellationToken));

    [HttpPost("sessions")]
    public async Task<IActionResult> CreateSession([FromBody] YogaSessionRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.CreateSessionAsync(request, userId, ClientIp, cancellationToken))
            : Unauthorized();

    [HttpPost("classes/{id:int}/sessions/weekly")]
    public async Task<IActionResult> CreateWeeklySessions(int id, [FromBody] YogaWeeklySessionsRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.CreateWeeklySessionsAsync(id, request, userId, ClientIp, cancellationToken))
            : Unauthorized();

    [HttpPut("sessions/{id:int}")]
    public async Task<IActionResult> UpdateSession(int id, [FromBody] YogaSessionRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.UpdateSessionAsync(id, request, userId, ClientIp, cancellationToken))
            : Unauthorized();

    [HttpPost("sessions/{id:int}/cancel")]
    public async Task<IActionResult> CancelSession(int id, [FromBody] CancelYogaSessionRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.CancelSessionAsync(id, request, userId, ClientIp, cancellationToken))
            : Unauthorized();

    /// <summary>UC-37 View Yoga Schedule: public timetable with free seats.</summary>
    [HttpGet("schedule")]
    [AllowAnonymous]
    public async Task<IActionResult> GetSchedule([FromQuery] YogaScheduleQuery query, CancellationToken cancellationToken) =>
        this.ToActionResult(await _service.GetPublishedScheduleAsync(query, cancellationToken));

    private string? ClientIp => HttpContext.Connection.RemoteIpAddress?.ToString();
}

/// <summary>UC-41 View Assigned Yoga Classes: the signed-in instructor's sessions and rosters.</summary>
[ApiController]
[Route("api/yoga/assigned")]
[Authorize(Roles = YogaClassService.InstructorRole)]
[Produces("application/json")]
public sealed class YogaInstructorController : ControllerBase
{
    private readonly IYogaClassService _service;

    public YogaInstructorController(IYogaClassService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> GetAssigned([FromQuery] YogaScheduleQuery query, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.GetAssignedSessionsAsync(userId, query with { InstructorUserId = null }, cancellationToken))
            : Unauthorized();

    /// <summary>GBR-146: the instructor's classes that were cancelled, with the reason.</summary>
    [HttpGet("cancelled")]
    public async Task<IActionResult> GetCancelled(CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.GetAssignedCancelledClassesAsync(userId, cancellationToken))
            : Unauthorized();
}

/// <summary>UC-38 Book Yoga Class &amp; Reserve Mat (Member).</summary>
[ApiController]
[Route("api/yoga/bookings")]
[Authorize(Roles = "Member,PT,YogaInstructor")]
[Produces("application/json")]
public sealed class YogaBookingsController : ControllerBase
{
    private readonly IYogaBookingService _service;

    public YogaBookingsController(IYogaBookingService service) => _service = service;

    /// <summary>UC-40 View My Yoga Bookings: upcoming, past sessions with attendance, waitlist.</summary>
    [HttpGet("mine")]
    public async Task<IActionResult> GetMine(CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.GetMyBookingsAsync(userId, cancellationToken))
            : Unauthorized();

    /// <summary>Studio floorplan: which mats are free.</summary>
    [HttpGet("classes/{classId:int}/mats")]
    [Authorize(Roles = "Member,PT")]
    public async Task<IActionResult> GetMats(int classId, CancellationToken cancellationToken) =>
        this.ToActionResult(await _service.GetMatMapAsync(classId, cancellationToken));

    [HttpPost]
    [Authorize(Roles = "Member,PT")]
    public async Task<IActionResult> Book([FromBody] YogaBookingRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.BookAsync(userId, request, cancellationToken))
            : Unauthorized();

    /// <summary>UC-39 Cancel Yoga Booking. Within 2 hours the first call returns MSG-34; resend with ConfirmLateCancellation.</summary>
    [HttpPost("{id:int}/cancel")]
    public async Task<IActionResult> Cancel(int id, [FromBody] CancelYogaBookingRequest? request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.CancelAsync(userId, id, request ?? new CancelYogaBookingRequest(), cancellationToken))
            : Unauthorized();
}

/// <summary>The signed-in user's yoga plan level, for the timetable's buy / book buttons. Any role (Customers have no plan yet).</summary>
[ApiController]
[Route("api/yoga/my-plan")]
[Authorize]
[Produces("application/json")]
public sealed class YogaMyPlanController : ControllerBase
{
    private readonly IYogaBookingService _service;

    public YogaMyPlanController(IYogaBookingService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.GetMyPlanAsync(userId, cancellationToken))
            : Unauthorized();
}

/// <summary>UC-42 Take Yoga Attendance: the session's Yoga Instructor only (GBR-86).</summary>
[ApiController]
[Route("api/yoga/sessions/{sessionId:int}/attendance")]
[Authorize(Roles = YogaClassService.InstructorRole)]
[Produces("application/json")]
public sealed class YogaAttendanceController : ControllerBase
{
    private readonly IYogaAttendanceService _service;

    public YogaAttendanceController(IYogaAttendanceService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> GetRoster(int sessionId, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.GetRosterAsync(sessionId, userId, cancellationToken))
            : Unauthorized();

    /// <summary>A member's QR code scanned at the session marks them Attended (GBR-88).</summary>
    [HttpPost("qr")]
    public async Task<IActionResult> ScanQr(int sessionId, YogaAttendanceQrRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.ScanQrAsync(sessionId, userId, request, cancellationToken))
            : Unauthorized();

    /// <summary>Submit Roster: saves the marks and closes the session for editing.</summary>
    [HttpPost]
    public async Task<IActionResult> Submit(int sessionId, SubmitYogaAttendanceRequest request, CancellationToken cancellationToken) =>
        User.GetUserId() is { } userId
            ? this.ToActionResult(await _service.SubmitAsync(sessionId, userId, request, cancellationToken))
            : Unauthorized();
}
