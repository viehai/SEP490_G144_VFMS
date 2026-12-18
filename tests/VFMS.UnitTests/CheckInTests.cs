using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Contracts.CheckIn;
using VFMS.Contracts.CheckIn.Validators;
using VFMS.Domain.Common;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.UnitTests;

public sealed partial class CheckInTests
{
    private static readonly TimeProvider Clock = new FixedClock(new DateTimeOffset(2026, 11, 7, 3, 0, 0, TimeSpan.Zero));
    private static float[] Descriptor(float v = 0.1f) => Enumerable.Repeat(v, 128).ToArray();

    [Fact]
    public void ValidatorRequiresConsentAnd128FiniteValues()
    {
        var validator = new RegisterFaceRequestValidator();
        Assert.True(validator.Validate(new RegisterFaceRequest(Descriptor(), true)).IsValid);
        Assert.False(validator.Validate(new RegisterFaceRequest(Descriptor(), false)).IsValid);
        Assert.False(validator.Validate(new RegisterFaceRequest(new float[64], true)).IsValid);
        var bad = Descriptor();
        bad[3] = float.NaN;
        Assert.False(validator.Validate(new RegisterFaceRequest(bad, true)).IsValid);
    }

    [Fact]
    public async Task RegisterStoresOnlyEncryptedTemplateWithConsentTime()
    {
        var repo = new RepoFake();
        var service = new FaceProfileService(repo, new ProtectorFake(), Clock);

        var result = await service.RegisterAsync("u1", new RegisterFaceRequest(Descriptor(), true), null);

        Assert.Equal(201, result.StatusCode);
        Assert.True(result.Data!.IsRegistered);
        Assert.Equal(Clock.GetUtcNow().UtcDateTime, repo.Face!.ConsentGrantedAt);
        Assert.Equal(ProtectorFake.Marker, repo.Face.FaceNetEmbedding[0]);
        Assert.DoesNotContain("0.1", Assert.Single(repo.Audits).NewValue);
    }

    [Fact]
    public async Task RegisterWithoutConsentIsRejected()
    {
        var repo = new RepoFake();
        var result = await new FaceProfileService(repo, new ProtectorFake(), Clock)
            .RegisterAsync("u1", new RegisterFaceRequest(Descriptor(), false), null);
        Assert.Equal("FACE_CONSENT_REQUIRED", result.ErrorCode);
        Assert.Null(repo.Face);
    }

    [Fact]
    public async Task DeleteErasesTemplateAndReRegisterReusesRecord()
    {
        var repo = new RepoFake();
        var service = new FaceProfileService(repo, new ProtectorFake(), Clock);
        await service.RegisterAsync("u1", new RegisterFaceRequest(Descriptor(), true), null);

        var deleted = await service.DeleteAsync("u1", null);

        Assert.False(deleted.Data!.IsRegistered);
        Assert.Empty(repo.Face!.FaceNetEmbedding);
        Assert.False(repo.Face.IsActive);
        Assert.Equal(404, (await service.DeleteAsync("u1", null)).StatusCode);

        var again = await service.RegisterAsync("u1", new RegisterFaceRequest(Descriptor(0.2f), true), null);
        Assert.Equal(200, again.StatusCode);
        Assert.True(repo.Face.IsActive);
        Assert.False(repo.Face.IsDeleted);
    }

    [Fact]
    public async Task ActiveCheckInsShowOccupancyDurationAndSearch()
    {
        var repo = new RepoFake();
        repo.Active.Add(new CheckIn
        {
            Id = 1, MemberUserId = "m1", Member = new ApplicationUser { FullName = "An Nguyen", PhoneNumber = "0901" },
            CheckinTime = Clock.GetUtcNow().UtcDateTime.AddMinutes(-45), CheckinMethod = CheckInMethod.FaceRecognition, Status = CheckInStatus.Active
        });
        repo.Active.Add(new CheckIn
        {
            Id = 2, MemberUserId = "m2", Member = new ApplicationUser { FullName = "Binh Tran", PhoneNumber = "0902" },
            CheckinTime = Clock.GetUtcNow().UtcDateTime.AddMinutes(-10), CheckinMethod = CheckInMethod.ManualStaff,
            HandledByUser = new ApplicationUser { FullName = "Staff A" }, Status = CheckInStatus.Active,
            MemberMembership = new MemberMembership { OrderItem = new OrderItem { Order = new Order { OrderNumber = "ORD-20261107-AB12" } } }
        });
        repo.TodayCount = 7;
        var service = new ActiveCheckInService(repo, Clock, peakThreshold: 2);

        var all = (await service.GetActiveAsync(null)).Data!;
        var filtered = (await service.GetActiveAsync("binh")).Data!;

        Assert.Equal(2, all.CurrentOccupancy);
        Assert.Equal(7, all.CheckInsToday);
        Assert.Equal(45, all.Items[0].MinutesInside);
        Assert.Equal("Staff A", Assert.Single(filtered.Items).HandledByName);
        var byNumber = (await service.GetActiveAsync("ord-20261107-ab12")).Data!;   // membership (order) number, UC "View Active Check-ins"
        Assert.Equal(2, Assert.Single(byNumber.Items).CheckInId);
        Assert.Equal(2, filtered.CurrentOccupancy);
        Assert.True(all.IsPeak);   // 2 inside, threshold 2
        Assert.False((await new ActiveCheckInService(repo, Clock, peakThreshold: 3).GetActiveAsync(null)).Data!.IsPeak);
    }

    // ── UC-44 kiosk check-in ─────────────────────────────────────

    private static DateTime Now => Clock.GetUtcNow().UtcDateTime;
    private static readonly DateOnly Today = new(2026, 11, 7);   // 03:00 UTC = 10:00 gym time

    private static MemberMembership Membership(string user, MembershipStatus status = MembershipStatus.Active,
        int startOffset = -10, int endOffset = 20, ComponentType type = ComponentType.GYM) => new()
    {
        Id = 7, MemberUserId = user, MembershipStatus = status,
        StartDate = Today.AddDays(startOffset), EndDate = Today.AddDays(endOffset),
        PackageComponent = new PackageComponent { ComponentType = type }
    };

    private static (RepoFake Repo, CheckInService Service, MemberQrService Qr) Kiosk()
    {
        var repo = new RepoFake();
        var qr = new MemberQrService(repo, Clock);
        return (repo, new CheckInService(repo, repo, new ProtectorFake(), qr, Clock), qr);
    }

    private static async Task<KioskScanRequest> QrScan(MemberQrService qr, string user) =>
        new(null, (await qr.IssueAsync(user)).Data!.Token);

    [Fact]
    public async Task KioskMatchesFaceAndChecksInActiveMember()
    {
        var (repo, service, _) = Kiosk();
        repo.Memberships.Add(Membership("m1"));
        repo.Faces.Add(new FaceData { UserId = "m1", IsActive = true, FaceNetEmbedding = new ProtectorFake().Protect(Descriptor(0.1f)) });
        repo.Faces.Add(new FaceData { UserId = "m2", IsActive = true, FaceNetEmbedding = new ProtectorFake().Protect(Descriptor(0.3f)) });

        var ok = await service.KioskCheckInAsync(new KioskScanRequest(Descriptor(0.11f), null));
        var stranger = await service.KioskCheckInAsync(new KioskScanRequest(Descriptor(-0.5f), null));

        Assert.Equal(201, ok.StatusCode);
        Assert.Equal("m1", ok.Data!.MemberUserId);
        Assert.StartsWith("Chào mừng trở lại, Member m1!", ok.Data.Message);
        Assert.Equal(Today.AddDays(20), ok.Data.ValidThrough);
        var visit = repo.Active.Single(c => c.MemberUserId == "m1");
        Assert.Equal(CheckInMethod.FaceRecognition, visit.CheckinMethod);
        Assert.Equal(7, visit.MemberMembershipId);
        Assert.Null(visit.HandledByUserId);
        Assert.Equal(Now, repo.Faces[0].LastUsedAt);
        Assert.Equal(403, stranger.StatusCode);
    }

    [Theory]
    [InlineData(MembershipStatus.Frozen, "Đang bảo lưu")]
    [InlineData(MembershipStatus.Suspended, "Tạm ngưng")]
    [InlineData(MembershipStatus.Active, "Hết hạn")]
    public async Task RefusedCheckInNamesTheMembershipStatus(MembershipStatus status, string shown)   // MSG-36 "with the status"
    {
        var (repo, service, qr) = Kiosk();
        repo.Memberships.Add(Membership("m1", status, -40, status == MembershipStatus.Active ? -1 : 20));

        var result = await service.KioskCheckInAsync(await QrScan(qr, "m1"));

        Assert.Equal(403, result.StatusCode);
        Assert.EndsWith($"Vui lòng liên hệ quầy lễ tân. Trạng thái gói: {shown}.", result.ErrorMessage);
    }

    [Theory]
    [InlineData(ComponentType.GYM)]
    [InlineData(ComponentType.YOGA)]
    [InlineData(ComponentType.PT)]
    public async Task AnySingleActivePlanPermitsGateAndDeskCheckIn(ComponentType type)
    {
        var (repo, service, qr) = Kiosk();
        var plan = Membership("m1", type: type);
        // Check-in at 10:00. A plan's training hours do not override gate eligibility.
        plan.PackageComponent.AccessStartTime = new TimeOnly(17, 0);
        plan.PackageComponent.AccessEndTime = new TimeOnly(20, 0);
        repo.Memberships.Add(plan);
        repo.Memberships.Add(Membership("m1", MembershipStatus.Frozen, endOffset: 90));
        var scan = await QrScan(qr, "m1");

        var desk = Assert.Single((await service.SearchMembersAsync("m1")).Data!);
        Assert.Equal(("Active", plan.EndDate), (desk.MembershipStatus, desk.ValidThrough));
        Assert.Equal("CheckIn", (await service.KioskScanAsync(scan)).Data!.Action);
        Assert.Equal("CheckOut", (await service.KioskScanAsync(scan)).Data!.Action);
        var manual = await service.ManualCheckInAsync("m1", "staff");
        Assert.Equal(plan.EndDate, manual.Data!.ValidThrough);

        plan.EndDate = Today.AddDays(-1);
        Assert.True((await service.ManualCheckOutAsync(manual.Data.CheckInId, "staff")).IsSuccess);
        Assert.Equal("ACCESS_DENIED", (await service.KioskScanAsync(scan)).ErrorCode);
        Assert.Equal("ACCESS_DENIED", (await service.ManualCheckInAsync("m1", "staff")).ErrorCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LockedMemberCannotEnterButCanStillLeave(bool useFace)   // BF-02: only check-in checks the lock
    {
        var (repo, service, qr) = Kiosk();
        repo.Memberships.Add(Membership("m1"));
        var face = Descriptor(0.1f);
        repo.Faces.Add(new FaceData { UserId = "m1", IsActive = true, FaceNetEmbedding = new ProtectorFake().Protect(face) });
        var scan = useFace ? new KioskScanRequest(face, null) : await QrScan(qr, "m1");
        repo.MemberStatus = AccountStatus.Locked;
        Assert.Equal("MEMBER_ACCOUNT_LOCKED", (await service.KioskScanAsync(scan)).ErrorCode);
        Assert.Equal("MEMBER_ACCOUNT_LOCKED", (await service.ManualCheckInAsync("m1", "staff")).ErrorCode);
        Assert.Empty(repo.Active);

        // Locked while inside: the kiosk scan, the kiosk check-out and the desk check-out all let the member leave.
        async Task<int> EnterThenLock()
        {
            repo.MemberStatus = AccountStatus.Active;
            var entry = await service.KioskCheckInAsync(scan);
            repo.MemberStatus = AccountStatus.Locked;
            return entry.Data!.CheckInId;
        }
        await EnterThenLock();
        var byScan = await service.KioskScanAsync(scan);
        Assert.Equal("CheckOut", byScan.Data!.Action);
        await EnterThenLock();
        Assert.True((await service.KioskCheckOutAsync(scan)).IsSuccess);
        var visitId = await EnterThenLock();
        Assert.True((await service.ManualCheckOutAsync(visitId, "staff")).IsSuccess);
        Assert.All(repo.Active, c => Assert.Equal(CheckInStatus.CheckedOut, c.Status));
        Assert.Equal("MEMBER_ACCOUNT_LOCKED", (await service.KioskScanAsync(scan)).ErrorCode);   // out again, so the scan is a check-in
    }

    [Fact]
    public async Task OneScanChecksInThenOut()   // kiosk decides the direction from whether the member is inside
    {
        var (repo, service, qr) = Kiosk();
        repo.Memberships.Add(Membership("m1", MembershipStatus.Active, -10, 20));

        var first = await service.KioskScanAsync(await QrScan(qr, "m1"));
        var second = await service.KioskScanAsync(await QrScan(qr, "m1"));
        var stranger = await service.KioskScanAsync(new KioskScanRequest(null, "unknown"));

        Assert.Equal(("CheckIn", 201), (first.Data!.Action, first.StatusCode));
        Assert.NotNull(first.Data.CheckIn);
        Assert.Equal("CheckOut", second.Data!.Action);
        Assert.NotNull(second.Data.CheckOut);
        Assert.Equal((403, "SCAN_NOT_RECOGNISED"), (stranger.StatusCode, stranger.ErrorCode));
    }

    [Theory]
    [InlineData(MembershipStatus.Frozen, -10, 20, 403)]
    [InlineData(MembershipStatus.Active, -40, -1, 403)]      // Active but past its end date = expired
    [InlineData(MembershipStatus.Suspended, -10, 20, 403)]
    [InlineData(MembershipStatus.Scheduled, 0, 30, 201)]     // starts today, worker has not flipped it yet
    [InlineData(MembershipStatus.Scheduled, 1, 30, 403)]
    public async Task OnlyAUsableMembershipOpensTheGate(MembershipStatus status, int start, int end, int expected)   // GBR-89
    {
        var (repo, service, qr) = Kiosk();
        repo.Memberships.Add(Membership("m1", status, start, end));

        var result = await service.KioskCheckInAsync(await QrScan(qr, "m1"));

        Assert.Equal(expected, result.StatusCode);
    }

    [Fact]
    public async Task ReEntryRightAfterCheckOutIsAllowedOpenVisitBlocksAndStaleVisitIsClosed()   // no cooldown, JOB-04
    {
        var (repo, service, qr) = Kiosk();
        repo.Memberships.Add(Membership("m1"));
        repo.Active.Add(new CheckIn { MemberUserId = "m1", CheckinTime = Now.AddMinutes(-1), Status = CheckInStatus.CheckedOut });

        Assert.Equal(201, (await service.KioskCheckInAsync(await QrScan(qr, "m1"))).StatusCode);

        repo.Active.Clear();
        var open = new CheckIn { MemberUserId = "m1", CheckinTime = Now.AddHours(-2), Status = CheckInStatus.Active };
        repo.Active.Add(open);
        Assert.Equal("ALREADY_CHECKED_IN", (await service.KioskCheckInAsync(await QrScan(qr, "m1"))).ErrorCode);

        open.CheckinTime = Now.AddHours(-7);
        var ok = await service.KioskCheckInAsync(await QrScan(qr, "m1"));
        Assert.Equal(201, ok.StatusCode);
        Assert.Equal(CheckInStatus.AutoClosed, open.Status);
        Assert.Equal(open.CheckinTime.AddHours(6), open.CheckoutTime);
    }

    [Fact]
    public async Task QrTokenLastsTheGymDayIsReusableAndReplacedOnlyOnRequest()
    {
        var repo = new RepoFake();
        var qr = new MemberQrService(repo, Clock);   // 10:00 gym time on 07/11
        var midnight = new DateTime(2026, 11, 7, 17, 0, 0, DateTimeKind.Utc);   // 00:00 on 08/11 gym time

        var today = (await qr.GetOrIssueAsync("m1")).Data!;
        Assert.Equal(64, today.Token.Length);
        Assert.Equal(midnight, today.ExpiresAt);
        Assert.Equal(today.Token, (await qr.GetOrIssueAsync("m1")).Data!.Token);   // reopening the page shows the same code

        Assert.Equal("m1", await qr.RedeemAsync(today.Token));   // check-in
        Assert.Equal("m1", await qr.RedeemAsync(today.Token));   // check-out with the same code

        var replaced = (await qr.IssueAsync("m1")).Data!;   // "Tạo mã mới"
        Assert.NotEqual(today.Token, replaced.Token);
        Assert.Null(await qr.RedeemAsync(today.Token));
        Assert.Equal(replaced.Token, (await qr.GetOrIssueAsync("m1")).Data!.Token);

        var nextDay = new MemberQrService(repo, new FixedClock(new DateTimeOffset(midnight)));
        Assert.Null(await nextDay.RedeemAsync(replaced.Token));
        Assert.NotEqual(replaced.Token, (await nextDay.GetOrIssueAsync("m1")).Data!.Token);   // a new day gets a new code
    }

    [Fact]
    public async Task FrontDeskSearchShowsEntryStatusAndManualCheckInRecordsStaff()   // UC-46
    {
        var (repo, service, _) = Kiosk();
        repo.Memberships.Add(Membership("m-active"));
        repo.Memberships.Add(Membership("m-expired", MembershipStatus.Active, -40, -1));
        repo.Memberships.Add(Membership("m-frozen", MembershipStatus.Frozen));

        var found = (await service.SearchMembersAsync("m-")).Data!.ToDictionary(r => r.MemberUserId);
        Assert.Equal(("Active", "Expired", "Frozen"), (found["m-active"].MembershipStatus, found["m-expired"].MembershipStatus, found["m-frozen"].MembershipStatus));
        Assert.Equal(404, (await service.SearchMembersAsync("nobody")).StatusCode);   // MSG-01

        var ok = await service.ManualCheckInAsync("m-active", "staff-1");
        var refused = await service.ManualCheckInAsync("m-frozen", "staff-1");

        Assert.Equal(201, ok.StatusCode);
        var visit = repo.Active.Single(c => c.MemberUserId == "m-active");
        Assert.Equal((CheckInMethod.ManualStaff, "staff-1"), (visit.CheckinMethod, visit.HandledByUserId));
        Assert.Equal(403, refused.StatusCode);
        var inside = (await service.SearchMembersAsync("m-active")).Data!.Single();
        Assert.Equal((true, visit.Id), (inside.IsCheckedIn, inside.OpenCheckInId));   // the desk checks out from the search row
    }

    [Fact]
    public async Task KioskCheckOutClosesTheOpenVisitOrRefuses()   // UC-45, GBR-91
    {
        var (repo, service, qr) = Kiosk();
        var open = new CheckIn { Id = 5, MemberUserId = "m1", CheckinTime = Now.AddMinutes(-90), Status = CheckInStatus.Active };
        repo.Active.Add(open);

        var result = await service.KioskCheckOutAsync(await QrScan(qr, "m1"));
        var none = await service.KioskCheckOutAsync(await QrScan(qr, "m1"));

        Assert.Equal(90, result.Data!.MinutesInside);
        Assert.Equal((CheckInStatus.CheckedOut, Now, CheckInMethod.QRCode), (open.Status, open.CheckoutTime!.Value, open.CheckoutMethod!.Value));
        Assert.Equal((403, "ACCESS_DENIED"), (none.StatusCode, none.ErrorCode));   // MSG-36: no open visit
    }

    [Fact]
    public async Task ManualCheckOutRecordsStaffAndRefusesClosedVisit()   // UC-47, GBR-91
    {
        var (repo, service, _) = Kiosk();
        var open = new CheckIn { Id = 5, MemberUserId = "m1", CheckinTime = Now.AddMinutes(-30), Status = CheckInStatus.Active, HandledByUserId = "staff-in" };
        repo.Active.Add(open);

        var result = await service.ManualCheckOutAsync(5, "staff-out");
        var again = await service.ManualCheckOutAsync(5, "staff-out");

        Assert.True(result.IsSuccess);
        Assert.Equal((CheckInStatus.CheckedOut, CheckInMethod.ManualStaff), (open.Status, open.CheckoutMethod!.Value));
        Assert.Equal(("staff-in", "staff-out"), (open.HandledByUserId, open.CheckedOutByUserId));
        Assert.Equal(404, again.StatusCode);
        Assert.Equal(404, (await service.ManualCheckOutAsync(99, "staff-out")).StatusCode);
    }

    [Fact]
    public void KioskScanNeedsExactlyOneOfFaceOrQr()
    {
        var validator = new KioskScanRequestValidator();
        Assert.True(validator.Validate(new KioskScanRequest(Descriptor(), null)).IsValid);
        Assert.True(validator.Validate(new KioskScanRequest(null, "ABC")).IsValid);
        Assert.False(validator.Validate(new KioskScanRequest(null, null)).IsValid);
        Assert.False(validator.Validate(new KioskScanRequest(Descriptor(), "ABC")).IsValid);
        Assert.False(validator.Validate(new KioskScanRequest(new float[3], null)).IsValid);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class ProtectorFake : IFaceTemplateProtector
    {
        public const byte Marker = 0xEE;
        public byte[] Protect(IReadOnlyList<float> descriptor) => [Marker, .. descriptor.SelectMany(BitConverter.GetBytes)];
        public float[] Unprotect(byte[] protectedTemplate) =>
            Enumerable.Range(0, (protectedTemplate.Length - 1) / 4).Select(i => BitConverter.ToSingle(protectedTemplate, 1 + i * 4)).ToArray();
    }

    private sealed class RepoFake : ICheckInRepository, IMembershipAccessRepository
    {
        public FaceData? Face { get; private set; }
        public List<AuditLog> Audits { get; } = [];
        public List<CheckIn> Active { get; } = [];
        public int TodayCount { get; set; }
        public AccountStatus MemberStatus { get; set; } = AccountStatus.Active;

        public void Add<TEntity>(TEntity entity) where TEntity : BaseEntity
        {
            if (entity is FaceData face) Face = face;
            if (entity is AuditLog audit) Audits.Add(audit);
            if (entity is CheckIn checkIn) { checkIn.Id = Active.Count + 100; Active.Add(checkIn); }
            if (entity is QRCode code) Qr.Add(code);
        }

        public List<FaceData> Faces { get; } = [];
        public List<QRCode> Qr { get; } = [];
        public List<MemberMembership> Memberships { get; } = [];

        public Task<IReadOnlyList<FaceData>> GetActiveFaceDataAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FaceData>>(Faces);
        public Task<IReadOnlyList<QRCode>> GetActiveQrCodesAsync(string? userId, string? token, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<QRCode>>(Qr.Where(q => q.IsActive && (userId == null || q.UserId == userId) && (token == null || q.QRToken == token)).ToList());
        public Task<T> WithMemberVisitAsync<T>(string userId, Func<ApplicationUser?, Task<T>> action, CancellationToken cancellationToken) =>
            action(new ApplicationUser { UserId = userId, FullName = "Member " + userId, AccountStatus = MemberStatus });
        public Task<OwnedMembershipAccess?> FindOwnedAsync(string memberId, int membershipId, CancellationToken ct) =>
            Task.FromResult(Memberships.Where(m => m.MemberUserId == memberId && m.Id == membershipId)
                .Select(m => new OwnedMembershipAccess(m.Id, m.PackageComponent.ComponentType, m.MembershipStatus, m.StartDate, m.EndDate))
                .FirstOrDefault());
        public Task<IReadOnlyList<EntryPlan>> GetEntryPlansAsync(IReadOnlyList<string> userIds, DateOnly today, DateTime nowUtc,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EntryPlan>>(Memberships.Where(m => userIds.Contains(m.MemberUserId))
                .Select(m => new EntryPlan(m.MemberUserId, m.Id,
                    MembershipRules.StatusOn(m.MembershipStatus, m.StartDate, m.EndDate, today).ToString(), m.EndDate)).ToList());
        public Task<CheckIn?> GetCheckInAsync(int id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Active.FirstOrDefault(c => c.Id == id));
        public Task<CheckIn?> GetOpenCheckInAsync(string userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Active.FirstOrDefault(c => c.MemberUserId == userId && c.Status == CheckInStatus.Active));
        public Task<IReadOnlyList<(ApplicationUser User, int? OpenCheckInId)>> SearchMembersAsync(
            string term, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<(ApplicationUser, int?)>>(Memberships
                .Select(m => m.MemberUserId).Distinct().Where(id => id.Contains(term))
                .Select(id => (new ApplicationUser { UserId = id, FullName = "Member " + id },
                    Active.FirstOrDefault(c => c.MemberUserId == id && c.Status == CheckInStatus.Active)?.Id))
                .ToList());

        public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int?> GetManagerGymAsync(string managerId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<ApplicationUser>> GetGymTrainersAsync(int gymId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string> ReturnTrainerToCustomerOrMemberAsync(ApplicationUser trainer, DateOnly today, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task ExecuteInTransactionAsync(Func<Task> work, CancellationToken cancellationToken = default) => work();
        public Task<IReadOnlyList<string>> GetActiveUserIdsInRoleAsync(string roleName, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<FaceData?> GetFaceDataAsync(string userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Face?.UserId == userId ? Face : null);
        public Task<IReadOnlyList<CheckIn>> GetActiveCheckInsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CheckIn>>(Active);
        public Task<int> CountCheckInsSinceAsync(DateTime utcFrom, CancellationToken cancellationToken = default) =>
            Task.FromResult(TodayCount);
    }
}
