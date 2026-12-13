using Microsoft.EntityFrameworkCore;
using VFMS.Contracts.Yoga;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Repositories;

namespace VFMS.IntegrationTests;

/// <summary>GBR-148 yoga class reviews against the real EF model: attendance check, unique index, hard delete, schedule averages.</summary>
public sealed partial class YogaPersistenceTests
{
    [Fact]
    public async Task CompletedClassIsReopenedAsALinkedDraftOnce()   // GBR-149
    {
        await using var db = new SqliteTestContext(_options);
        var classId = await CreatePublishedClassAsync(db, max: 2);
        var first = await db.YogaClasses.SingleAsync(c => c.Id == classId);
        first.ClassStatus = YogaClassStatus.Completed;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = new VFMS.Application.Services.YogaClassService(new YogaRepository(db), TimeProvider.System);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var form = new YogaClassRequest(first.YogaClassTypeId, "Morning Flow", "yi-1", "Beginner", 2, 1, 2, 60,
            DateTime.UtcNow.AddDays(9), today.AddDays(10), today.AddDays(40));

        var reopened = await service.ReopenClassAsync(classId, form, "manager", null);
        var again = await service.ReopenClassAsync(classId, form, "manager", null);

        Assert.Equal(201, reopened.StatusCode);
        var run2 = await db.YogaClasses.AsNoTracking().SingleAsync(c => c.Id == reopened.Data!.Id);
        Assert.Equal((YogaClassStatus.Draft, (int?)classId), (run2.ClassStatus, run2.OriginalClassId));
        Assert.Equal(YogaClassStatus.Completed, (await db.YogaClasses.AsNoTracking().SingleAsync(c => c.Id == classId)).ClassStatus);
        Assert.Equal("YOGA_CLASS_ALREADY_REOPENED", again.ErrorCode);
        Assert.Equal(2, await db.YogaClasses.CountAsync());
    }

    [Fact]
    public async Task ReviewIsUniquePerMemberAndClassAndCanBeWrittenAgainAfterDelete()
    {
        await using var db = new SqliteTestContext(_options);
        var gym = await db.Gyms.FirstAsync();
        foreach (var id in new[] { "r1", "r2" })
            db.AddRange(new ApplicationUser { UserId = id, Gym = gym, Email = id + "@example.com", FullName = id, PhoneNumber = "090100004" + id[1], PasswordHash = "x", AccountStatus = AccountStatus.Active },
                TestSeed.Membership(id, ComponentType.YOGA));
        await db.SaveChangesAsync();
        var classId = await CreatePublishedClassAsync(db, max: 2);
        var bookings = new VFMS.Application.Services.YogaBookingService(new YogaBookingRepository(db), TimeProvider.System);
        var present = (await bookings.BookAsync("r1", new YogaBookingRequest(classId))).Data!.BookingId!.Value;
        var absent = (await bookings.BookAsync("r2", new YogaBookingRequest(classId))).Data!.BookingId!.Value;
        var session = await db.YogaClassSchedules.AsNoTracking().SingleAsync();
        db.YogaAttendances.AddRange(
            new YogaAttendance { YogaClassScheduleId = session.Id, YogaBookingId = present, MemberUserId = "r1", InstructorUserId = "yi-1", AttendanceStatus = YogaAttendanceStatus.Present, RecordedAt = DateTime.UtcNow },
            new YogaAttendance { YogaClassScheduleId = session.Id, YogaBookingId = absent, MemberUserId = "r2", InstructorUserId = "yi-1", AttendanceStatus = YogaAttendanceStatus.NoShow, RecordedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        var reviews = new YogaClassReviewRepository(db);

        Assert.True(await reviews.AttendedAsync(classId, "r1"));
        Assert.False(await reviews.AttendedAsync(classId, "r2"));   // a no-show does not count

        Assert.True(await reviews.TryAddAsync(new YogaClassReview { YogaClassId = classId, MemberUserId = "r1", Rating = 4, Comment = "tốt" }));
        Assert.False(await reviews.TryAddAsync(new YogaClassReview { YogaClassId = classId, MemberUserId = "r1", Rating = 5, Comment = "lần hai" }));   // unique index

        var ratings = await new YogaRepository(db).GetClassRatingsAsync([classId, 999]);
        Assert.Equal((4.0, 1), ratings[classId]);
        Assert.False(ratings.ContainsKey(999));

        reviews.Remove((await reviews.GetReviewAsync(classId, "r1"))!);
        await reviews.SaveChangesAsync();
        Assert.True(await reviews.TryAddAsync(new YogaClassReview { YogaClassId = classId, MemberUserId = "r1", Rating = 2, Comment = "lại" }));
        Assert.Equal(1, await db.YogaClassReviews.IgnoreQueryFilters().CountAsync());   // hard delete: no hidden row left

        // GBR-149: a reopened run points at the first run; attending only the new run counts for the class.
        var first = await db.YogaClasses.AsNoTracking().SingleAsync(c => c.Id == classId);
        var run2 = new YogaClass
        {
            YogaClassTypeId = first.YogaClassTypeId,
            ClassName = first.ClassName,
            InstructorUserId = "yi-1",
            MinParticipants = 1,
            MaxParticipants = 2,
            DurationMinutes = 60,
            ClassStatus = YogaClassStatus.Open,
            StartDate = first.StartDate,
            EndDate = first.EndDate,
            RegistrationDeadline = first.RegistrationDeadline,
            OriginalClassId = classId
        };
        db.YogaClasses.Add(run2);
        await db.SaveChangesAsync();
        var run2Session = new YogaClassSchedule
        {
            YogaClassId = run2.Id,
            YogaStudioId = session.YogaStudioId,
            ScheduledDate = session.ScheduledDate.AddDays(1),
            StartTime = session.StartTime,
            EndTime = session.EndTime,
            ScheduleStatus = YogaScheduleStatus.Scheduled
        };
        db.YogaClassSchedules.Add(run2Session);
        await db.SaveChangesAsync();
        Assert.False(await reviews.AttendedAsync(classId, "r2"));
        db.YogaAttendances.Add(new YogaAttendance { YogaClassScheduleId = run2Session.Id, YogaBookingId = absent, MemberUserId = "r2", InstructorUserId = "yi-1", AttendanceStatus = YogaAttendanceStatus.Present, RecordedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        Assert.True(await reviews.AttendedAsync(classId, "r2"));
        Assert.Equal(2, (await new YogaRepository(db).GetClassRunsAsync(classId)).Count);

        // Manager/Staff list on /manager/feedback: search by class name, filter by stars.
        var (found, total) = await reviews.SearchAsync("Morning", 2, 1, 10);
        Assert.Equal(1, total);
        Assert.Equal(("Morning Flow", "r1"), (found.Single().YogaClass.ClassName, found.Single().Member.FullName));
        Assert.Equal(0, (await reviews.SearchAsync(null, 5, 1, 10)).Total);
    }
}
