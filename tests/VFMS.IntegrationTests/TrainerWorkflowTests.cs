using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mapster;
using MapsterMapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VFMS.Application.Interfaces;
using VFMS.Application.Mappings;
using VFMS.Application.Services;
using VFMS.Application.Settings;
using VFMS.Contracts.Common;
using VFMS.Contracts.Trainers;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;
using VFMS.Infrastructure.Identity;
using VFMS.Infrastructure.Repositories;
using VFMS.Infrastructure.Workers;

namespace VFMS.IntegrationTests;

public sealed class SqlTrainerFactAttribute : FactAttribute
{
    public SqlTrainerFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VFMS_TEST_SQL")))
            Skip = "Set VFMS_TEST_SQL for isolated SQL Server integration tests.";
    }
}

internal sealed class TrainerTestDatabase : IAsyncDisposable
{
    private readonly string databaseName = "VFMS_TrainerTest_" + Guid.NewGuid().ToString("N");
    private readonly string files = Path.Combine(Path.GetTempPath(), "VFMS_TrainerTest_" + Guid.NewGuid().ToString("N"));
    public VfmsDbContext Db { get; }
    public EphemeralDataProtectionProvider Protection { get; } = new();
    public IConfiguration Configuration { get; }
    public TrainerService Service { get; }
    public TrainerTestDatabase()
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("VFMS_TEST_SQL"))
        { InitialCatalog = databaseName, ConnectTimeout = 10 };
        Db = new(new DbContextOptionsBuilder<VfmsDbContext>().UseSqlServer(connection.ConnectionString).Options);
        Configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TrainerFiles:Root"] = files,
            ["JwtSettings:Secret"] = "Synthetic-test-signing-key-at-least-32-bytes-long",
            ["JwtSettings:Issuer"] = "vfms-tests",
            ["JwtSettings:Audience"] = "vfms-tests"
        }).Build();
        Service = CreateService(Db);
    }

    public VfmsDbContext CreateContext() => new(new DbContextOptionsBuilder<VfmsDbContext>()
        .UseSqlServer(Db.Database.GetConnectionString()).Options);

    public TrainerService CreateService(VfmsDbContext db, IPasswordHasher? passwords = null)
    {
        var mapping = new TypeAdapterConfig();
        mapping.Scan(typeof(TrainerMapping).Assembly);
        return new(new TrainerRepository(db, Protection, Configuration), passwords ?? new PasswordHasher(), new Mapper(mapping),
            new TrainerSetupLinkSettings
            {
                SetupPageUrl = Configuration["TrainerMail:SetupPageUrl"],
                ResetUrl = Configuration["PasswordReset:ResetUrl"]
            });
    }
    public async Task Initialize()
    {
        await Db.Database.MigrateAsync();
        var gym = new Gym { GymName = "Synthetic test gym" };
        Db.Add(gym); await Db.SaveChangesAsync();
        var manager = new ApplicationUser { UserId = "manager", GymId = gym.Id, FullName = "Test Manager", Email = "manager@example.test", PhoneNumber = "0900000099", AccountStatus = AccountStatus.Active };
        var role = new ApplicationRole { RoleName = "Manager" };
        // The AddTrainerRoles migration already seeds the PT role.
        if (!await Db.ApplicationRoles.AnyAsync(r => r.RoleName == "PT")) Db.Add(new ApplicationRole { RoleName = "PT" });
        Db.AddRange(manager, role); await Db.SaveChangesAsync();
        Db.Add(new ApplicationUserRole { UserId = manager.UserId, RoleId = role.Id }); await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
    }
    public static T Success<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, $"{result.ErrorCode}: {result.ErrorMessage}"); return result.Data!;
    }
    public static SubmitTrainerApplicationRequest Request => new("Test Trainer", "trainer@example.test", "0900000010", new(2000, 1, 1), "Other", "Strength training", 3, "Strength coach", true, [new("proof.pdf", "%PDF-1.7 synthetic"u8.ToArray())], TrainerRole: "PT");
    public async Task<TrainerApplication> Hire()
    {
        Success(await Service.Submit(Request, null, default));
        var app = await Db.TrainerApplications.SingleAsync();
        Success(await Service.Review(app.Id, new("Interview", null), "manager", default));
        Success(await Service.Review(app.Id, new("Interview", "Interview completed"), "manager", default));
        Success(await Service.Review(app.Id, new("Hire", "Verified", "Junior", null), "manager", default));
        Db.ChangeTracker.Clear();
        return await Db.TrainerApplications.SingleAsync();
    }
    public async Task<string> SetupToken(int applicationId)
    {
        var json = await Db.TrainerApplications.Where(x => x.Id == applicationId).Select(x => x.EmailQueueJson).SingleAsync();
        var mail = JsonSerializer.Deserialize<List<TrainerQueuedEmail>>(json)!.Single(x => x.Subject == "Set up your trainer account" && x.SentAt == null);
        var body = Protection.CreateProtector("VFMS.TrainerEmail.v1").Unprotect(mail.ProtectedBody);
        Assert.StartsWith("SETUP:", body);
        // Stands in for TrainerEmailWorker sending the link, which starts the 48 hours (GBR-04).
        var hiredUserId = await Db.TrainerApplications.Where(x => x.Id == applicationId).Select(x => x.HiredUserId).SingleAsync();
        await Db.ApplicationUsers.Where(u => u.UserId == hiredUserId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordSetupExpiresAt, DateTime.UtcNow.AddHours(48)));
        return body[6..];
    }
    public async ValueTask DisposeAsync()
    {
        try
        {
            Assert.StartsWith("VFMS_TrainerTest_", databaseName);
            Assert.Equal(databaseName, Db.Database.GetDbConnection().Database);
            await Db.Database.EnsureDeletedAsync();
        }
        finally
        {
            await Db.DisposeAsync();
            Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), Path.GetDirectoryName(Path.GetFullPath(files)));
            Assert.StartsWith("VFMS_TrainerTest_", Path.GetFileName(files));
            if (Directory.Exists(files)) Directory.Delete(files, true);
        }
    }
}

public class TrainerWorkflowTests
{
    [SqlTrainerFact]
    public async Task ConcurrentTrainerSetupHasExactlyOneWinner()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var application = await fixture.Hire();
        var token = await fixture.SetupToken(application.Id);
        using var bothValidated = new Barrier(2);
        var synchronizedHasher = new BeforeHashPasswordHasher(() =>
            Assert.True(bothValidated.SignalAndWait(TimeSpan.FromSeconds(15))));
        await using var firstDb = fixture.CreateContext();
        await using var secondDb = fixture.CreateContext();
        var first = fixture.CreateService(firstDb, synchronizedHasher);
        var second = fixture.CreateService(secondDb, synchronizedHasher);

        var results = await Task.WhenAll(
            Task.Run(() => first.Setup(new(token, "FirstPassword1!"), default)),
            Task.Run(() => second.Setup(new(token, "SecondPassword1!"), default)));

        Assert.Single(results, result => result.IsSuccess);
        Assert.Single(results, result => result.ErrorCode == "TRAINER_SETUP_INVALID");
        var user = await fixture.Db.ApplicationUsers.AsNoTracking().SingleAsync(x => x.UserId == application.HiredUserId);
        Assert.Equal(AccountStatus.Active, user.AccountStatus);
        Assert.Null(user.PasswordSetupTokenHash);
        Assert.Null(user.PasswordSetupExpiresAt);
        var winningPassword = results[0].IsSuccess ? "FirstPassword1!" : "SecondPassword1!";
        Assert.True(new PasswordHasher().Verify(winningPassword, user.PasswordHash));
        Assert.Equal(1, await fixture.Db.AuditLogs.CountAsync(log => log.ActorUserId == user.UserId &&
            log.AuditEntity == nameof(ApplicationUser) && log.NewValue!.Contains("TrainerPasswordSetup")));
    }

    [SqlTrainerFact]
    public async Task TrainerSetupRechecksRoleWhenConsumingToken()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var application = await fixture.Hire();
        var token = await fixture.SetupToken(application.Id);
        await using var setupDb = fixture.CreateContext();
        using var rolesDb = fixture.CreateContext();
        var managerRoleId = await rolesDb.ApplicationRoles.Where(role => role.RoleName == nameof(UserRole.Manager))
            .Select(role => role.Id).SingleAsync();
        var service = fixture.CreateService(setupDb, new BeforeHashPasswordHasher(() =>
            rolesDb.ApplicationUserRoles.Where(role => role.UserId == application.HiredUserId)
                .ExecuteUpdate(update => update.SetProperty(role => role.RoleId, managerRoleId))));

        var result = await service.Setup(new(token, "TrainerPassword1!"), default);

        Assert.Equal("TRAINER_SETUP_INVALID", result.ErrorCode);
        var user = await fixture.Db.ApplicationUsers.AsNoTracking().SingleAsync(x => x.UserId == application.HiredUserId);
        Assert.Equal(AccountStatus.PendingVerification, user.AccountStatus);
        Assert.NotNull(user.PasswordSetupTokenHash);
    }

    [SqlTrainerFact]
    public async Task CustomerPurposeDigestDoesNotAuthorizeTrainerSetup()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var application = await fixture.Hire();
        var token = await fixture.SetupToken(application.Id);
        var customerHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"VFMS:customer-password-setup:v1:{token}")));
        await fixture.Db.ApplicationUsers.Where(x => x.UserId == application.HiredUserId)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.PasswordSetupTokenHash, customerHash));

        var result = await fixture.Service.Setup(new(token, "TrainerPassword1!"), default);

        Assert.Equal("TRAINER_SETUP_INVALID", result.ErrorCode);
        var user = await fixture.Db.ApplicationUsers.AsNoTracking().SingleAsync(x => x.UserId == application.HiredUserId);
        Assert.Equal(AccountStatus.PendingVerification, user.AccountStatus);
        Assert.Equal(customerHash, user.PasswordSetupTokenHash);
    }

    [SqlTrainerFact]
    public async Task LegacyTrainerTokenRequiresReissueAndReplacementRequiresHiredApplication()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var application = await fixture.Hire();
        var token = await fixture.SetupToken(application.Id);
        var legacyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        await fixture.Db.ApplicationUsers.Where(x => x.UserId == application.HiredUserId)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.PasswordSetupTokenHash, legacyHash));
        var legacy = await fixture.Service.Setup(new(token, "TrainerPassword1!"), default);
        Assert.Equal("TRAINER_SETUP_INVALID", legacy.ErrorCode);

        TrainerTestDatabase.Success(await fixture.Service.ResendSetup(application.Id, "manager", default));
        var replacementToken = await fixture.SetupToken(application.Id);
        Assert.NotEqual(token, replacementToken);
        await fixture.Db.TrainerApplications.Where(x => x.Id == application.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.HiredUserId, (string?)null));

        var unlinked = await fixture.Service.Setup(new(replacementToken, "TrainerPassword1!"), default);

        Assert.Equal("TRAINER_SETUP_INVALID", unlinked.ErrorCode);
        fixture.Db.ChangeTracker.Clear();
        await fixture.Db.TrainerApplications.Where(x => x.Id == application.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.HiredUserId, application.HiredUserId));
        TrainerTestDatabase.Success(await fixture.Service.Setup(new(replacementToken, "TrainerPassword1!"), default));
    }

    private sealed class BeforeHashPasswordHasher(Action beforeHash) : IPasswordHasher
    {
        private readonly PasswordHasher _hasher = new();

        public string Hash(string password)
        {
            beforeHash();
            return _hasher.Hash(password);
        }

        public bool Verify(string password, string hash) => _hasher.Verify(password, hash);
    }

    [SqlTrainerFact]
    public async Task TrainerSetupEmailUsesSharedEmailServiceAndFrontendUrl()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var application = await fixture.Hire();
        var token = await fixture.SetupToken(application.Id);
        await fixture.Db.ApplicationUsers.Where(u => u.UserId == application.HiredUserId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordSetupExpiresAt, (DateTime?)null));

        fixture.Configuration["PasswordReset:ResetUrl"] = "https://gym.example.test/auth/reset-password";
        var email = new CapturedTrainerEmail();
        var services = new ServiceCollection();
        services.AddDbContext<VfmsDbContext>(options => options.UseSqlServer(fixture.Db.Database.GetConnectionString()));
        services.AddSingleton<IEmailService>(email);
        services.AddScoped<ITrainerService>(sp => fixture.CreateService(sp.GetRequiredService<VfmsDbContext>()));
        await using var provider = services.BuildServiceProvider();
        using var worker = new TrainerEmailWorker(provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<TrainerEmailWorker>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await worker.StartAsync(default);
        try
        {
            var message = await email.Delivery.Task.WaitAsync(timeout.Token);
            Assert.Equal(TrainerTestDatabase.Request.Email, message.Recipient);
            Assert.Equal("Thiết lập tài khoản huấn luyện viên", message.Subject);
            Assert.Contains($"https://gym.example.test/auth/trainer-setup?token={Uri.EscapeDataString(token)}", message.Body);

            while (true)
            {
                var json = await fixture.Db.TrainerApplications.Where(x => x.Id == application.Id)
                    .Select(x => x.EmailQueueJson).SingleAsync(timeout.Token);
                var setup = JsonSerializer.Deserialize<List<TrainerQueuedEmail>>(json)!.Single(x => x.Subject == "Set up your trainer account");
                if (setup.SentAt is not null)
                {
                    Assert.Empty(setup.ProtectedBody);
                    // GBR-04: 48 hours from sending, not from hiring.
                    var expires = await fixture.Db.ApplicationUsers.AsNoTracking().Where(u => u.UserId == application.HiredUserId)
                        .Select(u => u.PasswordSetupExpiresAt).SingleAsync(timeout.Token);
                    Assert.Equal(setup.SentAt.Value.AddHours(48), expires!.Value, TimeSpan.FromSeconds(1));
                    break;
                }
                await Task.Delay(50, timeout.Token);
            }
        }
        finally
        {
            await worker.StopAsync(default);
        }
    }

    private sealed class CapturedTrainerEmail : IEmailService
    {
        public bool IsConfigured => true;
        public TaskCompletionSource<(string Recipient, string Subject, string Body)> Delivery { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task SendAsync(string recipient, string subject, string textBody, CancellationToken cancellationToken = default)
        {
            Delivery.TrySetResult((recipient, subject, textBody));
            return Task.CompletedTask;
        }
    }

    [SqlTrainerFact]
    public async Task Verified_existing_account_can_update_with_current_email()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service; var request = TrainerTestDatabase.Request;
        var customerRole = new ApplicationRole { RoleName = "Customer" };
        var customer = new ApplicationUser
        {
            UserId = "existing-customer",
            GymId = await db.Gyms.Select(x => x.Id).SingleAsync(),
            FullName = "Existing Customer",
            Email = "current@example.test",
            PhoneNumber = request.PhoneNumber,
            PasswordHash = new PasswordHasher().Hash("OriginalPassword1!"),
            AccountStatus = AccountStatus.Active
        };
        db.AddRange(customerRole, customer); await db.SaveChangesAsync();
        db.Add(new ApplicationUserRole { UserId = customer.UserId, RoleId = customerRole.Id }); await db.SaveChangesAsync();
        var passwordBefore = customer.PasswordHash;
        TrainerTestDatabase.Success(await service.Submit(request, null, default));
        var original = await db.TrainerApplications.SingleAsync();
        TrainerTestDatabase.Success(await service.Review(original.Id, new("Interview", null), "manager", default));
        TrainerTestDatabase.Success(await service.Review(original.Id, new("Interview", "Identity checked"), "manager", default));
        var detail = TrainerTestDatabase.Success(await service.Application(original.Id, "manager", default));
        // UC 3.2 step 8.2: a phone-only match is never linked automatically; the Manager verifies and picks it.
        Assert.Equal("Ambiguous", detail.AccountMatch!.Status);
        var candidate = Assert.Single(detail.AccountMatch.Matches!);
        Assert.Equal((customer.UserId, false, true, true), (candidate.UserId, candidate.EmailMatches, candidate.PhoneMatches, candidate.Eligible));
        Assert.Equal("TRAINER_IDENTITY_CONFLICT", (await service.Review(original.Id, new("Hire", "Not picked", "Senior", null), "manager", default)).ErrorCode);
        TrainerTestDatabase.Success(await service.Review(original.Id,
            new("Hire", "Verified matching phone", "Senior", candidate.UserId), "manager", default));
        Assert.Equal(2, await db.ApplicationUsers.CountAsync());
        // UC 3.2 step 7: the linked account keeps only the PT role.
        Assert.Equal(["PT"], await db.ApplicationUserRoles.Where(x => x.UserId == customer.UserId)
            .Select(x => x.Role.RoleName).ToListAsync());
        // UC 3.3: identity comes from the account and TrainerProfile, so the form may leave personal details empty.
        var update = request with { ApplicationType = "ProfileUpdate", Email = "", PhoneNumber = "", FullName = "", Specialty = "Yoga" };
        TrainerTestDatabase.Success(await service.Submit(update, customer.UserId, default));
        var firstUpdate = await db.TrainerApplications.SingleAsync(x => x.ApplicationType == "ProfileUpdate");
        TrainerTestDatabase.Success(await service.Review(firstUpdate.Id, new("Reject", "Resubmit certificate"), "manager", default));
        Assert.Equal("TRAINER_PROFILE_UPDATE_COOLDOWN", (await service.Submit(update, customer.UserId, default)).ErrorCode);
        firstUpdate = await db.TrainerApplications.SingleAsync(x => x.Id == firstUpdate.Id);
        firstUpdate.SubmittedAt = DateTime.UtcNow.AddMinutes(-10);
        await db.SaveChangesAsync();
        var retried = TrainerTestDatabase.Success(await service.Submit(update, customer.UserId, default));
        Assert.Equal(2, retried.SubmissionAttempt);
        var stored = await db.TrainerApplications.SingleAsync(x => x.TrackingCode == retried.TrackingCode);
        Assert.Equal((customer.UserId, customer.Email, customer.PhoneNumber), (stored.ApplicantUserId, stored.Email, stored.PhoneNumber));
        var unchangedAccount = await db.ApplicationUsers.SingleAsync(x => x.UserId == customer.UserId);
        Assert.Equal(passwordBefore, unchangedAccount.PasswordHash); Assert.Equal(customer.Email, unchangedAccount.Email);
        Assert.Null(unchangedAccount.PasswordSetupTokenHash); Assert.Equal(AccountStatus.Active, unchangedAccount.AccountStatus);
        Assert.Equal(1, await db.ApplicationUserRoles.CountAsync(x => x.UserId == customer.UserId));
    }

    [SqlTrainerFact]
    public async Task TrainerAccessCanBeChangedUnderTheSqlServerVisitLock()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var hired = await fixture.Hire();
        var trainerId = hired.HiredUserId!;
        await using (var db = fixture.CreateContext())
        {
            var service = new TrainerGymAccessService(new CheckInRepository(db), TimeProvider.System);
            var revoked = TrainerTestDatabase.Success(await service.SetAccessAsync("manager", trainerId, false, default));
            Assert.False(revoked.Enabled);
        }
        Assert.True((await fixture.Db.ApplicationUsers.AsNoTracking().SingleAsync(u => u.UserId == trainerId)).TrainerGymAccessRevoked);
    }

    [SqlTrainerFact]
    public async Task PT_not_accepting_for_more_than_60_days_loses_only_the_PT_role()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var hired = await fixture.Hire();
        TrainerTestDatabase.Success(await fixture.Service.Setup(
            new(await fixture.SetupToken(hired.Id), "TestPassword1!"), default));
        var db = fixture.Db;
        var profile = await db.TrainerProfiles.SingleAsync();
        if (!await db.ApplicationRoles.AnyAsync(r => r.RoleName == "Customer"))
            db.Add(new ApplicationRole { RoleName = "Customer" });
        profile.NotAcceptingSince = new DateOnly(2026, 1, 1);
        profile.AcceptingNewMembers = false;
        await db.SaveChangesAsync();
        var workerService = new PersonalTrainingService(new PersonalTrainingRepository(db), TimeProvider.System, null!, null!, null!);
        await workerService.ExpireInactiveTrainers(new DateOnly(2026, 3, 2), default);
        Assert.True((await db.TrainerProfiles.AsNoTracking().SingleAsync()).IsActive);
        await workerService.ExpireInactiveTrainers(new DateOnly(2026, 3, 3), default);
        Assert.False((await db.TrainerProfiles.SingleAsync()).IsActive);
        Assert.Equal(["Customer"], await db.ApplicationUserRoles.Where(x => x.UserId == profile.PTUserId)
            .Select(x => x.Role.RoleName).ToListAsync());
        Assert.Equal(AccountStatus.Active, (await db.ApplicationUsers.SingleAsync(x => x.UserId == profile.PTUserId)).AccountStatus);

        // The removed trainer can apply again and be rehired: the old profile is reactivated with the PT role.
        foreach (var previous in await db.TrainerApplications.ToListAsync())
            previous.SubmittedAt = DateTime.UtcNow.AddMinutes(-11);
        await db.SaveChangesAsync();
        TrainerTestDatabase.Success(await fixture.Service.Submit(TrainerTestDatabase.Request, null, default));
        var again = await db.TrainerApplications.OrderByDescending(x => x.Id).FirstAsync();
        TrainerTestDatabase.Success(await fixture.Service.Review(again.Id, new("Interview", null), "manager", default));
        TrainerTestDatabase.Success(await fixture.Service.Review(again.Id, new("Interview", "Returning trainer"), "manager", default));
        var match = TrainerTestDatabase.Success(await fixture.Service.Application(again.Id, "manager", default)).AccountMatch;
        Assert.Equal(("Matched", profile.PTUserId), (match!.Status, match.UserId));
        TrainerTestDatabase.Success(await fixture.Service.Review(again.Id,
            new("Hire", "Rehired", "Master", profile.PTUserId), "manager", default));
        var rehired = await db.TrainerProfiles.AsNoTracking().SingleAsync();
        Assert.Equal((profile.Id, true, true, TrainerLevel.Master), (rehired.Id, rehired.IsActive, rehired.AcceptingNewMembers, rehired.Level));
        Assert.Null(rehired.NotAcceptingSince);
        Assert.Equal(["PT"], await db.ApplicationUserRoles.Where(x => x.UserId == profile.PTUserId)
            .Select(x => x.Role.RoleName).ToListAsync());
    }

    [SqlTrainerFact]
    public async Task PT_accepting_status_changes_immediately_and_tracks_the_not_accepting_start()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var hired = await fixture.Hire();
        var service = fixture.Service;
        TrainerTestDatabase.Success(await service.Setup(new(await fixture.SetupToken(hired.Id), "TestPassword1!"), default));
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        // New trainers start 'Accepting New Members', so the GBR-104 60-day count does not run.
        var stored = await fixture.Db.TrainerProfiles.AsNoTracking().SingleAsync();
        Assert.True(stored.AcceptingNewMembers);
        Assert.Null(stored.NotAcceptingSince);

        // A contract with no session taught yet (the membership link is not needed here, so its FK check is off).
        await fixture.Db.Database.ExecuteSqlRawAsync("ALTER TABLE PTPurchases NOCHECK CONSTRAINT ALL");
        var contract = new PTPurchase
        {
            MemberUserId = "manager",
            PTUserId = stored.PTUserId,
            StartDate = today,
            EndDate = today.AddDays(30)
        };
        fixture.Db.Add(contract);
        await fixture.Db.SaveChangesAsync();

        var stopped = TrainerTestDatabase.Success(await service.SetReadiness(false, stored.PTUserId, default));
        Assert.False(stopped.IsAcceptingNewMembers);
        Assert.Equal(today, (await fixture.Db.TrainerProfiles.AsNoTracking().SingleAsync()).NotAcceptingSince);

        var accepting = TrainerTestDatabase.Success(await service.SetReadiness(true, stored.PTUserId, default));
        Assert.True(accepting.IsAcceptingNewMembers);
        var profile = TrainerTestDatabase.Success(await service.Mine(stored.PTUserId, default)).Profile;
        Assert.True(profile.IsAcceptingNewMembers);
        Assert.Null(profile.NotAcceptingSince);
    }

    [SqlTrainerFact]
    public async Task Profile_update_can_replace_and_add_certificate_urls_after_manager_approval()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var service = fixture.Service;
        var hired = await fixture.Hire();
        TrainerTestDatabase.Success(await service.Setup(new(await fixture.SetupToken(hired.Id), "TestPassword1!"), default));
        var userId = (await fixture.Db.TrainerProfiles.SingleAsync()).PTUserId;
        var before = TrainerTestDatabase.Success(await service.Mine(userId, default));
        var oldId = Assert.Single(before.Certificates).Id;
        var request = TrainerTestDatabase.Request with
        {
            ApplicationType = "ProfileUpdate",
            Certificates = [],
            CertificateUrls = null,
            CertificateLinks = [new("https://certificates.example.test/revised", oldId),
                new("https://certificates.example.test/additional")]
        };
        // UC 3.3: a replacement must target one distinct published certificate.
        Assert.Equal("TRAINER_CERTIFICATE_TARGET_INVALID", (await service.Submit(request with
        {
            CertificateLinks = [new("https://certificates.example.test/revised", "not-published")]
        }, userId, default)).ErrorCode);
        TrainerTestDatabase.Success(await service.Submit(request, userId, default));
        var application = await fixture.Db.TrainerApplications.SingleAsync(x => x.ApplicationType == "ProfileUpdate");
        Assert.DoesNotContain(TrainerTestDatabase.Success(await service.Public(before.Profile.Id, default)).Certificates,
            certificate => certificate.IsExternalLink);
        // The Manager sees which published certificate each link replaces.
        var pending = TrainerTestDatabase.Success(await service.Application(application.Id, "manager", default)).Certificates;
        Assert.Equal(before.Certificates[0].FileName,
            pending.Single(c => c.DownloadUrl.EndsWith("/revised")).Replaces);
        Assert.Null(pending.Single(c => c.DownloadUrl.EndsWith("/additional")).Replaces);
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Approve", "Verified links"), "manager", default));
        var certificates = TrainerTestDatabase.Success(await service.Public(before.Profile.Id, default)).Certificates;
        Assert.Equal(2, certificates.Count);
        Assert.DoesNotContain(certificates, certificate => certificate.Id == oldId);
        Assert.Contains(certificates, certificate => certificate.DownloadUrl == "https://certificates.example.test/revised");
        Assert.Contains(certificates, certificate => certificate.DownloadUrl == "https://certificates.example.test/additional");
    }

    [SqlTrainerFact]
    public async Task Yoga_recruitment_hires_a_yoga_instructor_who_manages_the_profile_but_not_PT_features()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service;
        var yoga = TrainerTestDatabase.Request with { TrainerRole = "Yoga", Specialty = "Hatha yoga" };
        TrainerTestDatabase.Success(await service.Submit(yoga, null, default));
        var application = await db.TrainerApplications.SingleAsync();
        Assert.Equal("Yoga", TrainerTestDatabase.Success(await service.Application(application.Id, "manager", default)).TrainerRole);
        Assert.Single(TrainerTestDatabase.Success(await service.Applications(new(TrainerRole: "Yoga"), "manager", default)).Items);
        Assert.Empty(TrainerTestDatabase.Success(await service.Applications(new(TrainerRole: "PT"), "manager", default)).Items);

        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", "Interview completed"), "manager", default));
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Hire", "Verified", "Junior", null), "manager", default));
        db.ChangeTracker.Clear();
        var profile = await db.TrainerProfiles.Include(p => p.TrainerRole).SingleAsync();
        Assert.Equal("Yoga", profile.TrainerRole!.RoleName);
        Assert.Equal("Hatha yoga", profile.Specialty);
        // UC 3.2 step 7: Trainer Role Yoga grants the YogaInstructor login role, not PT.
        Assert.Equal(["YogaInstructor"], await db.ApplicationUserRoles.Where(x => x.UserId == profile.PTUserId)
            .Select(x => x.Role.RoleName).ToListAsync());
        TrainerTestDatabase.Success(await service.Setup(new(await fixture.SetupToken(application.Id), "TestPassword1!"), default));

        // UC 3.3: a Yoga trainer manages the shared profile; accepting status (UC 4.12) stays PT-only.
        Assert.Equal("Yoga", TrainerTestDatabase.Success(await service.Mine(profile.PTUserId, default)).Profile.TrainerRole);
        TrainerTestDatabase.Success(await service.Update(new("Yoga coach biography"), profile.PTUserId, default));
        Assert.Equal(403, (await service.SetReadiness(false, profile.PTUserId, default)).StatusCode);

        // UC 3.4: the directory lists the Yoga trainer and filters by Trainer Role.
        Assert.Single(TrainerTestDatabase.Success(await service.Search(new(TrainerRole: "Yoga"), default)).Items);
        Assert.Empty(TrainerTestDatabase.Success(await service.Search(new(TrainerRole: "PT"), default)).Items);
        Assert.Single(TrainerTestDatabase.Success(await service.Search(new(Search: "Hatha"), default)).Items);

        // GBR-107: an active Yoga trainer cannot submit another recruitment, signed in or not.
        Assert.Equal("TRAINER_NOT_ELIGIBLE", (await service.Submit(yoga with { TrainerRole = "PT" }, null, default)).ErrorCode);
        Assert.Equal("TRAINER_NOT_ELIGIBLE", (await service.Submit(yoga with { Email = "other@example.test", PhoneNumber = "0900000078" },
            profile.PTUserId, default)).ErrorCode);
    }

    [SqlTrainerFact]
    public async Task Signed_in_member_without_customer_role_can_apply()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var db = fixture.Db;
        var memberRole = await db.ApplicationRoles.SingleOrDefaultAsync(r => r.RoleName == "Member") ?? new ApplicationRole { RoleName = "Member" };
        var member = new ApplicationUser
        {
            UserId = "member-only",
            GymId = await db.Gyms.Select(x => x.Id).SingleAsync(),
            FullName = "Member Only",
            Email = "member.only@example.test",
            PhoneNumber = "0900000098",
            PasswordHash = new PasswordHasher().Hash("OriginalPassword1!"),
            AccountStatus = AccountStatus.Active
        };
        db.AddRange(memberRole, member); await db.SaveChangesAsync();
        db.Add(new ApplicationUserRole { UserId = member.UserId, RoleId = memberRole.Id }); await db.SaveChangesAsync();

        var receipt = TrainerTestDatabase.Success(await fixture.Service.Submit(TrainerTestDatabase.Request with
        {
            Email = member.Email,
            PhoneNumber = member.PhoneNumber
        }, member.UserId, default));
        Assert.Equal("Pending", receipt.Status);
    }

    [SqlTrainerFact]
    public async Task Manager_can_pause_and_resume_new_recruitment_submissions()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var service = fixture.Service;
        Assert.True(TrainerTestDatabase.Success(await service.RecruitmentStatus(default)).IsAcceptingApplications);
        TrainerTestDatabase.Success(await service.SetRecruitmentStatus(false, "manager", default));
        Assert.False(TrainerTestDatabase.Success(await service.RecruitmentStatus(default)).IsAcceptingApplications);
        Assert.Equal("TRAINER_RECRUITMENT_CLOSED",
            (await service.Submit(TrainerTestDatabase.Request, null, default)).ErrorCode);
        TrainerTestDatabase.Success(await service.SetRecruitmentStatus(true, "manager", default));
        TrainerTestDatabase.Success(await service.Submit(TrainerTestDatabase.Request, null, default));
    }

    [SqlTrainerFact]
    public async Task RecruitmentCertificateLinkIsPrivateUntilHireAndAccountConflictsBlockHire()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var db = fixture.Db;
        var service = fixture.Service;
        const string url = "https://certificates.example.test/verify/123";
        var request = TrainerTestDatabase.Request with { Certificates = [], CertificateUrls = [url] };
        TrainerTestDatabase.Success(await service.Submit(request, null, default));
        var application = await db.TrainerApplications.SingleAsync();
        var review = TrainerTestDatabase.Success(await service.Application(application.Id, "manager", default));
        Assert.Equal("None", review.AccountMatch!.Status);
        var evidence = Assert.Single(review.Certificates);
        Assert.True(evidence.IsExternalLink);
        Assert.Equal(url, evidence.DownloadUrl);
        Assert.Equal(404, (await service.ApplicationDocument(application.Id, evidence.Id, null, default)).StatusCode);
        Assert.Empty(TrainerTestDatabase.Success(await service.Search(new(), default)).Items);
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", "Verified"), "manager", default));

        var gymId = await db.Gyms.Select(g => g.Id).SingleAsync();
        var emailMatch = new ApplicationUser
        {
            UserId = "email-match",
            GymId = gymId,
            Email = request.Email,
            PhoneNumber = "0900000020",
            FullName = "Email Match",
            AccountStatus = AccountStatus.Active
        };
        var phoneMatch = new ApplicationUser
        {
            UserId = "phone-match",
            GymId = gymId,
            Email = "phone@example.test",
            PhoneNumber = request.PhoneNumber,
            FullName = "Phone Match",
            AccountStatus = AccountStatus.Active
        };
        db.AddRange(emailMatch, phoneMatch);
        await db.SaveChangesAsync();
        var ambiguous = TrainerTestDatabase.Success(await service.Application(application.Id, "manager", default)).AccountMatch!;
        Assert.Equal("Ambiguous", ambiguous.Status);
        Assert.NotNull(ambiguous.Matches);
        Assert.Collection(ambiguous.Matches!.OrderBy(match => match.UserId),
            match =>
            {
                Assert.Equal("email-match", match.UserId);
                Assert.Equal("Email Match", match.FullName);
                Assert.Equal(request.Email, match.Email);
                Assert.Equal("0900000020", match.PhoneNumber);
                Assert.True(match.EmailMatches);
                Assert.False(match.PhoneMatches);
            },
            match =>
            {
                Assert.Equal("phone-match", match.UserId);
                Assert.Equal("Phone Match", match.FullName);
                Assert.Equal("phone@example.test", match.Email);
                Assert.Equal(request.PhoneNumber, match.PhoneNumber);
                Assert.False(match.EmailMatches);
                Assert.True(match.PhoneMatches);
            });
        var blocked = await service.Review(application.Id, new("Hire", "Verified", "Senior"), "manager", default);
        Assert.Equal("TRAINER_IDENTITY_CONFLICT", blocked.ErrorCode);

        db.Remove(await db.ApplicationUsers.SingleAsync(u => u.UserId == "phone-match"));
        await db.SaveChangesAsync();
        var match = TrainerTestDatabase.Success(await service.Application(application.Id, "manager", default)).AccountMatch!;
        TrainerTestDatabase.Success(await service.Review(application.Id,
            new("Hire", "Verified", "Senior", match.UserId), "manager", default));
        var profile = await db.TrainerProfiles.SingleAsync();
        var published = TrainerTestDatabase.Success(await service.Public(profile.Id, default));
        Assert.False(published.IsOwnProfile);
        Assert.True(TrainerTestDatabase.Success(await service.Public(profile.Id, default, match.UserId)).IsOwnProfile);
        Assert.Equal(evidence, Assert.Single(published.Certificates));
    }

    [SqlTrainerFact]
    public async Task RecruitmentCooldownMatchesEitherContactAndAllowsPendingResubmissionAfterTenMinutes()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var request = TrainerTestDatabase.Request;
        var service = fixture.Service;
        TrainerTestDatabase.Success(await service.Submit(request, null, default));
        Assert.Equal("RECRUITMENT_COOLDOWN", (await service.Submit(request with { PhoneNumber = "0900000011" }, null, default)).ErrorCode);
        Assert.Equal("RECRUITMENT_COOLDOWN", (await service.Submit(request with { Email = "second@example.test", PhoneNumber = "0900 000 010" }, null, default)).ErrorCode);
        var unrelated = TrainerTestDatabase.Success(await service.Submit(request with { Email = "unrelated@example.test", PhoneNumber = "0900000012" }, null, default));
        Assert.Equal(1, unrelated.SubmissionAttempt);

        var original = await fixture.Db.TrainerApplications.SingleAsync(application => application.Email == request.Email);
        original.SubmittedAt = DateTime.UtcNow.AddMinutes(-10);
        await fixture.Db.SaveChangesAsync();
        var resubmission = TrainerTestDatabase.Success(await service.Submit(request with { Email = "second@example.test" }, null, default));
        Assert.Equal(2, resubmission.SubmissionAttempt);
        Assert.Equal(3, await fixture.Db.TrainerApplications.CountAsync());
    }

    [SqlTrainerFact]
    public async Task RecruitmentUsesTheSameGmailIdentityForCooldownHistoryAndHiring()
    {
        await using var fixture = new TrainerTestDatabase();
        await fixture.Initialize();
        var db = fixture.Db;
        var service = fixture.Service;
        var request = TrainerTestDatabase.Request with { Email = "trainer.test@gmail.com" };
        var alias = request with { Email = "trainertest@gmail.com", PhoneNumber = "0900000011" };
        var gymId = await db.Gyms.Select(gym => gym.Id).SingleAsync();
        db.Add(new ApplicationUser
        {
            UserId = "gmail-existing",
            GymId = gymId,
            Email = request.Email,
            PhoneNumber = "0900000020",
            FullName = "Existing applicant",
            AccountStatus = AccountStatus.Active
        });
        await db.SaveChangesAsync();

        TrainerTestDatabase.Success(await service.Submit(request, null, default));
        Assert.Equal("RECRUITMENT_COOLDOWN", (await service.Submit(alias, null, default)).ErrorCode);
        var original = await db.TrainerApplications.SingleAsync();
        original.SubmittedAt = DateTime.UtcNow.AddMinutes(-10);
        await db.SaveChangesAsync();

        var receipt = TrainerTestDatabase.Success(await service.Submit(alias, null, default));
        Assert.Equal(2, receipt.SubmissionAttempt);
        var latest = await db.TrainerApplications.SingleAsync(item => item.TrackingCode == receipt.TrackingCode);
        var detail = TrainerTestDatabase.Success(await service.Application(latest.Id, "manager", default));
        Assert.Equal(new[] { latest.Id, original.Id }, detail.SubmissionHistory!.Select(item => item.Id));
        Assert.Equal("gmail-existing", detail.AccountMatch!.UserId);

        TrainerTestDatabase.Success(await service.Review(latest.Id, new("Interview", null), "manager", default));
        TrainerTestDatabase.Success(await service.Review(latest.Id, new("Interview", "Verified"), "manager", default));
        TrainerTestDatabase.Success(await service.Review(latest.Id, new("Hire", "Verified", "Junior", detail.AccountMatch.UserId), "manager", default));
        Assert.Equal(2, await db.ApplicationUsers.CountAsync());
        Assert.Equal("gmail-existing", (await db.TrainerProfiles.SingleAsync()).PTUserId);
    }

    [SqlTrainerFact]
    public async Task Recruitment_setup_reissue_and_real_auth_rotation_preserve_single_use_tokens()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service;
        var receipt = TrainerTestDatabase.Success(await service.Submit(TrainerTestDatabase.Request, null, default));
        Assert.Equal("Pending", receipt.Status);
        Assert.Equal(1, await db.ApplicationUsers.CountAsync());
        Assert.Equal("RECRUITMENT_COOLDOWN", (await service.Submit(TrainerTestDatabase.Request, null, default)).ErrorCode);
        var app = await db.TrainerApplications.SingleAsync();
        var receiptEmail = JsonSerializer.Deserialize<List<TrainerQueuedEmail>>(app.EmailQueueJson)!.Single(x => x.Subject == "Đã nhận hồ sơ ứng tuyển huấn luyện viên");
        var receiptBody = fixture.Protection.CreateProtector("VFMS.TrainerEmail.v1").Unprotect(receiptEmail.ProtectedBody);
        Assert.Contains("Hồ sơ đang chờ xét duyệt.", receiptBody);
        var file = JsonSerializer.Deserialize<List<TrainerStoredFile>>(app.CertificatesJson)!.Single();
        Assert.Equal(404, (await service.ApplicationDocument(app.Id, file.Id, null, default)).StatusCode);
        Assert.Equal(TrainerTestDatabase.Request.Certificates[0].Content, TrainerTestDatabase.Success(await service.ApplicationDocument(app.Id, file.Id, "manager", default)).Content);
        Assert.Equal("TRAINER_INTERVIEW_REQUIRED", (await service.Review(app.Id, new("Hire", "Verified", "Junior", null), "manager", default)).ErrorCode);
        TrainerTestDatabase.Success(await service.Review(app.Id, new("Interview", null), "manager", default));
        TrainerTestDatabase.Success(await service.Review(app.Id, new("Interview", "Interview completed"), "manager", default));
        TrainerTestDatabase.Success(await service.Review(app.Id, new("Hire", "Verified", "Junior", null), "manager", default));
        TrainerTestDatabase.Success(await service.Review(app.Id, new("Hire", "Retry", "Junior", null), "manager", default));
        Assert.Equal(2, await db.ApplicationUsers.CountAsync()); Assert.Equal(1, await db.TrainerProfiles.CountAsync());
        Assert.Empty(TrainerTestDatabase.Success(await service.Search(new(), default)).Items);
        var initialUser = await db.ApplicationUsers.SingleAsync(x => x.Email == TrainerTestDatabase.Request.Email);
        // GBR-04: the link has no expiry, and so cannot be used, until it is sent.
        Assert.Null(initialUser.PasswordSetupExpiresAt);
        var originalToken = await fixture.SetupToken(app.Id);
        TrainerTestDatabase.Success(await service.ResendSetup(app.Id, "manager", default));
        var replacementToken = await fixture.SetupToken(app.Id); Assert.NotEqual(originalToken, replacementToken);
        Assert.Equal("TRAINER_SETUP_INVALID", (await service.Setup(new(originalToken, "TestPassword1!"), default)).ErrorCode);
        var user = await db.ApplicationUsers.AsNoTracking().SingleAsync(x => x.Email == TrainerTestDatabase.Request.Email);
        Assert.NotNull(user.PasswordSetupTokenHash); Assert.NotEqual(replacementToken, user.PasswordSetupTokenHash);
        Assert.InRange(user.PasswordSetupExpiresAt!.Value, DateTime.UtcNow.AddHours(47), DateTime.UtcNow.AddHours(49));
        var managerPasswordBefore = await db.ApplicationUsers.Where(x => x.UserId == "manager").Select(x => x.PasswordHash).SingleAsync();
        TrainerTestDatabase.Success(await service.Setup(new(replacementToken, "TestPassword1!"), default));
        Assert.Equal(managerPasswordBefore,
            await db.ApplicationUsers.Where(x => x.UserId == "manager").Select(x => x.PasswordHash).SingleAsync());
        Assert.False((await service.Setup(new(replacementToken, "OtherPassword1!"), default)).IsSuccess);
        db.ChangeTracker.Clear(); user = await db.ApplicationUsers.SingleAsync(x => x.UserId == user.UserId);
        Assert.Null(user.PasswordSetupTokenHash); Assert.Null(user.PasswordSetupExpiresAt);
        Assert.True(new PasswordHasher().Verify("TestPassword1!", user.PasswordHash));
        Assert.Single(TrainerTestDatabase.Success(await service.Search(new(), default)).Items);
        // Existing authentication must ignore the new onboarding fields for active accounts.
        user.PasswordSetupTokenHash = new string('A', 64); user.PasswordSetupExpiresAt = DateTime.UtcNow.AddHours(1); await db.SaveChangesAsync();
        var auth = new AuthService(new AuthRepository(db), new PasswordHasher(), new JwtTokenService(fixture.Configuration, db));
        Assert.Equal("AUTH_INVALID_CREDENTIALS", (await auth.LoginAsync(new(user.Email, "WrongPassword1!"), "127.0.0.1")).ErrorCode);
        var login = TrainerTestDatabase.Success(await auth.LoginAsync(new(user.Email, "TestPassword1!", true), "127.0.0.1"));
        Assert.Contains("PT", login.Roles); Assert.False(string.IsNullOrEmpty(login.AccessToken));
        var rotated = TrainerTestDatabase.Success(await auth.RefreshTokenAsync(new(login.RefreshToken), "127.0.0.1"));
        Assert.NotEqual(login.RefreshToken, rotated.RefreshToken);
        Assert.Equal("AUTH_INVALID_REFRESH_TOKEN", (await auth.RefreshTokenAsync(new(login.RefreshToken), null)).ErrorCode);
        TrainerTestDatabase.Success(await auth.LogoutAsync(new(rotated.RefreshToken)));
        Assert.Equal("AUTH_INVALID_REFRESH_TOKEN", (await auth.RefreshTokenAsync(new(rotated.RefreshToken), null)).ErrorCode);
        db.ChangeTracker.Clear();
        Assert.All(await db.RefreshTokens.ToListAsync(), t => Assert.NotNull(t.RevokedAt));
        Assert.NotNull((await db.ApplicationUsers.SingleAsync(x => x.UserId == user.UserId)).LastLoginAt);
    }

    [SqlTrainerFact]
    public async Task Profile_update_keeps_public_profile_until_approval_and_never_changes_accounts_or_roles()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service; var app = await fixture.Hire();
        var reviewed = TrainerTestDatabase.Success(await service.Application(app.Id, "manager", default));
        Assert.Equal("Interview completed", reviewed.InterviewNote);
        Assert.NotNull(reviewed.InterviewedAt);
        Assert.NotEqual(reviewed.InterviewNote, reviewed.ReviewNote);
        TrainerTestDatabase.Success(await service.Setup(new(await fixture.SetupToken(app.Id), "TestPassword1!"), default));
        var profile = await db.TrainerProfiles.SingleAsync(); var userId = profile.PTUserId;
        var userBefore = JsonSerializer.Serialize(await db.ApplicationUsers.AsNoTracking().OrderBy(x => x.UserId).Select(x => new { x.UserId, x.FullName, x.Email, x.PhoneNumber, x.PasswordHash, x.AccountStatus, x.PasswordSetupTokenHash, x.PasswordSetupExpiresAt }).ToListAsync());
        var rolesBefore = await db.ApplicationUserRoles.OrderBy(x => x.Id).Select(x => new { x.Id, x.UserId, x.RoleId }).ToListAsync();
        var oldDetail = TrainerTestDatabase.Success(await service.Public(profile.Id, default));
        var oldFile = oldDetail.Certificates.Single();
        var update = TrainerTestDatabase.Request with { ApplicationType = "ProfileUpdate", Specialty = "Mobility coaching", Bio = "Requested biography", Certificates = [new("yoga.pdf", "%PDF-1.7 yoga"u8.ToArray())] };
        Assert.Equal(403, (await service.Submit(update, null, default)).StatusCode);
        TrainerTestDatabase.Success(await service.Submit(update, userId, default));
        Assert.Equal("TRAINER_CHANGE_PENDING", (await service.Submit(update, userId, default)).ErrorCode);
        var pending = await db.TrainerApplications.SingleAsync(x => x.ApplicationType == "ProfileUpdate");
        var pendingFile = JsonSerializer.Deserialize<List<TrainerStoredFile>>(pending.CertificatesJson)!.Single();
        var stillPublic = TrainerTestDatabase.Success(await service.Public(profile.Id, default));
        Assert.Equal("Strength training", stillPublic.Profile.Specialty); Assert.Equal(oldFile.Id, stillPublic.Certificates.Single().Id);
        Assert.Equal("PT", stillPublic.Profile.TrainerRole);
        Assert.Single(TrainerTestDatabase.Success(await service.Search(new(TrainerRole: "PT"), default)).Items);
        Assert.Empty(TrainerTestDatabase.Success(await service.Search(new(TrainerRole: "Yoga"), default)).Items);
        Assert.Single(TrainerTestDatabase.Success(await service.Search(new(Search: "Strength"), default)).Items);
        Assert.Equal(404, (await service.Document(profile.Id, pendingFile.Id, null, default)).StatusCode);
        Assert.Equal(404, (await service.ApplicationDocument(pending.Id, pendingFile.Id, null, default)).StatusCode);
        TrainerTestDatabase.Success(await service.ApplicationDocument(pending.Id, pendingFile.Id, userId, default));
        Assert.Equal(403, (await service.Review(pending.Id, new("Approve", "Self approval"), userId, default)).StatusCode);
        TrainerTestDatabase.Success(await service.Review(pending.Id, new("Approve", "Verified credentials"), "manager", default));
        var approved = TrainerTestDatabase.Success(await service.Public(profile.Id, default));
        Assert.Equal("Mobility coaching", approved.Profile.Specialty);
        Assert.Equal("PT", approved.Profile.TrainerRole);
        Assert.Contains(approved.Certificates, file => file.Id == pendingFile.Id);
        Assert.Contains(approved.Certificates, file => file.Id == oldFile.Id);
        Assert.Equal(oldDetail.Profile.Bio, approved.Profile.Bio);
        Assert.Equal(update.Certificates[0].Content, TrainerTestDatabase.Success(await service.Document(profile.Id, pendingFile.Id, null, default)).Content);
        TrainerTestDatabase.Success(await service.Document(profile.Id, oldFile.Id, null, default));
        Assert.Equal(404, (await service.Document(profile.Id + 1000, pendingFile.Id, null, default)).StatusCode);
        Assert.False((await service.Review(pending.Id, new("Approve", "Repeat"), "manager", default)).IsSuccess);
        pending = await db.TrainerApplications.SingleAsync(x => x.Id == pending.Id);
        pending.SubmittedAt = DateTime.UtcNow.AddMinutes(-11);
        await db.SaveChangesAsync();
        TrainerTestDatabase.Success(await service.Submit(update with { Specialty = "Strength training" }, userId, default));
        var rejected = await db.TrainerApplications.SingleAsync(x => x.ApplicationType == "ProfileUpdate" && x.ApplicationStatus == TrainerApplicationStatus.Pending);
        var profileBeforeReject = await db.TrainerProfiles.AsNoTracking().Select(x => new { x.Specialty, x.CertificatesJson, x.Bio, x.AvatarJson, x.Level }).SingleAsync();
        TrainerTestDatabase.Success(await service.Review(rejected.Id, new("Reject", "Certificate not verified"), "manager", default));
        db.ChangeTracker.Clear();
        Assert.Equal(profileBeforeReject, await db.TrainerProfiles.AsNoTracking().Select(x => new { x.Specialty, x.CertificatesJson, x.Bio, x.AvatarJson, x.Level }).SingleAsync());
        Assert.Equal(2, await db.TrainerApplications.CountAsync(x => x.ApplicantUserId == userId));
        Assert.Equal(TrainerApplicationStatus.Rejected, (await db.TrainerApplications.SingleAsync(x => x.Id == rejected.Id)).ApplicationStatus);

        var replacement = update with
        {
            Certificates = [new("replacement.pdf", "%PDF-1.7 replacement"u8.ToArray(), oldFile.Id)]
        };
        rejected = await db.TrainerApplications.SingleAsync(x => x.Id == rejected.Id);
        rejected.SubmittedAt = DateTime.UtcNow.AddMinutes(-10);
        await db.SaveChangesAsync();
        TrainerTestDatabase.Success(await service.Submit(replacement, userId, default));
        var edit = await db.TrainerApplications.SingleAsync(x => x.ApplicationType == "ProfileUpdate" &&
            x.ApplicationStatus == TrainerApplicationStatus.Pending);
        var history = TrainerTestDatabase.Success(await service.Application(edit.Id, "manager", default)).SubmissionHistory!;
        Assert.Equal(new[] { edit.Id, rejected.Id, pending.Id }, history.Select(x => x.Id));
        TrainerTestDatabase.Success(await service.Review(edit.Id, new("Approve", "Verified replacement"), "manager", default));
        var afterEdit = TrainerTestDatabase.Success(await service.Public(profile.Id, default));
        Assert.DoesNotContain(afterEdit.Certificates, file => file.Id == oldFile.Id);
        Assert.Contains(afterEdit.Certificates, file => file.Id == pendingFile.Id);
        Assert.Contains(afterEdit.Certificates, file => file.FileName == "replacement.pdf");
        Assert.Equal(userBefore, JsonSerializer.Serialize(await db.ApplicationUsers.AsNoTracking().OrderBy(x => x.UserId).Select(x => new { x.UserId, x.FullName, x.Email, x.PhoneNumber, x.PasswordHash, x.AccountStatus, x.PasswordSetupTokenHash, x.PasswordSetupExpiresAt }).ToListAsync()));
        Assert.Equal(rolesBefore, await db.ApplicationUserRoles.OrderBy(x => x.Id).Select(x => new { x.Id, x.UserId, x.RoleId }).ToListAsync());
        Assert.Equal(1, await db.TrainerProfiles.CountAsync());
        Assert.True(await db.AuditLogs.AnyAsync());
    }

    private static async Task<ApplicationUser> AddUser(VfmsDbContext db, string id, string email, string phone, string? role = null)
    {
        var user = new ApplicationUser
        {
            UserId = id,
            GymId = await db.Gyms.Select(g => g.Id).SingleAsync(),
            FullName = id,
            Email = email,
            PhoneNumber = phone,
            AccountStatus = AccountStatus.Active
        };
        db.Add(user);
        if (role != null)
        {
            var roleEntity = await db.ApplicationRoles.SingleOrDefaultAsync(r => r.RoleName == role) ?? new ApplicationRole { RoleName = role };
            db.Add(new ApplicationUserRole { UserId = id, Role = roleEntity });
        }
        await db.SaveChangesAsync();
        return user;
    }

    [SqlTrainerFact]
    public async Task Employees_cannot_apply_and_hiring_closes_other_applications_with_the_same_phone()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service; var request = TrainerTestDatabase.Request;
        await AddUser(db, "staff", "staff@example.test", "0900000050", "Staff");
        // GBR-107: Staff email (any Gmail dot variant included) cannot apply.
        Assert.Equal("TRAINER_NOT_ELIGIBLE", (await service.Submit(request with { Email = "staff@example.test" }, null, default)).ErrorCode);
        // GBR-107: a signed-in Staff account is ineligible with the same code, whatever contacts the form carries.
        Assert.Equal("TRAINER_NOT_ELIGIBLE", (await service.Submit(request with { Email = "other-staff@example.test", PhoneNumber = "0900000051" }, "staff", default)).ErrorCode);

        TrainerTestDatabase.Success(await service.Submit(request, null, default));
        var first = await db.TrainerApplications.SingleAsync();
        first.SubmittedAt = DateTime.UtcNow.AddMinutes(-10); await db.SaveChangesAsync();
        TrainerTestDatabase.Success(await service.Submit(request with { Email = "second@example.test" }, null, default));
        var second = await db.TrainerApplications.SingleAsync(x => x.Id != first.Id);
        TrainerTestDatabase.Success(await service.Review(second.Id, new("Interview", null), "manager", default));
        TrainerTestDatabase.Success(await service.Review(second.Id, new("Interview", "Interview completed"), "manager", default));
        TrainerTestDatabase.Success(await service.Review(second.Id, new("Hire", "Verified", "Junior", null), "manager", default));

        db.ChangeTracker.Clear();
        var closed = await db.TrainerApplications.SingleAsync(x => x.Id == first.Id);
        Assert.Equal(TrainerApplicationStatus.Rejected, closed.ApplicationStatus);
        Assert.Contains("Tự động đóng", closed.ReviewNote);
        var profile = await db.TrainerProfiles.SingleAsync();
        Assert.Equal(await db.TrainerApplications.Where(application => application.Id == second.Id)
            .Select(application => application.HiredUserId).SingleAsync(), profile.PTUserId);

        // An active trainer's phone blocks a new application under another email.
        TrainerTestDatabase.Success(await service.Setup(new(await fixture.SetupToken(second.Id), "TestPassword1!"), default));
        await db.TrainerApplications.ForEachAsync(x => x.SubmittedAt = DateTime.UtcNow.AddMinutes(-20));
        await db.SaveChangesAsync();
        Assert.Equal("TRAINER_NOT_ELIGIBLE", (await service.Submit(request with { Email = "third@example.test" }, null, default)).ErrorCode);
    }

    [SqlTrainerFact]
    public async Task Manager_picks_one_eligible_account_when_application_matches_several()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service; var request = TrainerTestDatabase.Request;
        TrainerTestDatabase.Success(await service.Submit(request, null, default));
        var application = await db.TrainerApplications.SingleAsync();
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", "Interview completed"), "manager", default));
        await AddUser(db, "email-match", request.Email, "0900000020", "Customer");
        await AddUser(db, "phone-staff", "phone@example.test", request.PhoneNumber, "Staff");

        var match = TrainerTestDatabase.Success(await service.Application(application.Id, "manager", default)).AccountMatch!;
        Assert.Equal("Ambiguous", match.Status);
        Assert.True(match.Matches!.Single(m => m.UserId == "email-match").Eligible);
        Assert.False(match.Matches!.Single(m => m.UserId == "phone-staff").Eligible);

        Assert.Equal("TRAINER_IDENTITY_CONFLICT", (await service.Review(application.Id,
            new("Hire", "Verified", "Senior", "phone-staff"), "manager", default)).ErrorCode);
        TrainerTestDatabase.Success(await service.Review(application.Id,
            new("Hire", "Verified in person", "Senior", "email-match"), "manager", default));
        Assert.Equal("email-match", (await db.TrainerProfiles.SingleAsync()).PTUserId);
        Assert.Equal(3, await db.ApplicationUsers.CountAsync());
    }

    private static async Task<MemberMembership> AddMembership(VfmsDbContext db, string userId, ComponentType type,
        MembershipStatus status, DateOnly end)
    {
        // Only the membership, its component and its order line matter here; skip the package/order graph.
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE [MemberMemberships] NOCHECK CONSTRAINT ALL; " +
            "ALTER TABLE [PackageComponents] NOCHECK CONSTRAINT ALL; ALTER TABLE [OrderItems] NOCHECK CONSTRAINT ALL; " +
            "ALTER TABLE [MembershipFreezes] NOCHECK CONSTRAINT ALL");
        var component = new PackageComponent { ComponentType = type };
        var item = new OrderItem { BeneficiaryUserId = userId, PackageNameSnapshot = $"{type} plan" };
        db.AddRange(component, item); await db.SaveChangesAsync();
        var membership = new MemberMembership
        {
            OrderItemId = item.Id,
            PackageComponentId = component.Id,
            MemberUserId = userId,
            MembershipStatus = status,
            StartDate = end.AddDays(-30),
            EndDate = end
        };
        db.Add(membership); await db.SaveChangesAsync();
        return membership;
    }

    // UC 3.1: a signed-in applicant with a live gym membership must confirm it ends on hire before the application is accepted.
    [SqlTrainerFact]
    public async Task Submit_requires_confirmation_while_the_applicant_has_a_live_gym_membership()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service; var request = TrainerTestDatabase.Request;
        var customer = await AddUser(db, "gym-customer", request.Email, request.PhoneNumber, "Customer");
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        await AddMembership(db, customer.UserId, ComponentType.GYM, MembershipStatus.Active, today.AddDays(20));
        await AddMembership(db, customer.UserId, ComponentType.YOGA, MembershipStatus.Active, today.AddDays(20));
        await AddMembership(db, customer.UserId, ComponentType.GYM, MembershipStatus.Expired, today.AddDays(-5));

        var prefill = TrainerTestDatabase.Success(await service.ApplicantPrefill(customer.UserId, default));
        Assert.Equal("GYM plan", Assert.Single(prefill.GymMemberships!).PackageName);
        Assert.Equal("TRAINER_LOGIN_REQUIRED", (await service.Submit(request with
            { Email = "different@example.test", AcknowledgeMembershipEnd = true }, null, default)).ErrorCode);
        Assert.Equal("TRAINER_LOGIN_REQUIRED", (await service.Submit(request with
            { PhoneNumber = "0900000033" }, null, default)).ErrorCode);
        Assert.Equal("TRAINER_MEMBERSHIP_CONFIRM_REQUIRED", (await service.Submit(request, customer.UserId, default)).ErrorCode);
        Assert.Empty(await db.TrainerApplications.ToListAsync());
        Assert.Equal("TRAINER_MEMBERSHIP_CONFIRM_REQUIRED", (await service.Submit(
            request with { AcknowledgeMembershipEnd = true }, customer.UserId, default)).ErrorCode);
        TrainerTestDatabase.Success(await service.Submit(request with
        {
            AcknowledgeMembershipEnd = true,
            AcknowledgedGymMembershipIds = [Assert.Single(prefill.GymMemberships!).MembershipId]
        }, customer.UserId, default));
        Assert.Single(await db.TrainerApplications.ToListAsync());
    }

    // UC 3.2 step 8.1: hiring ends the account's own gym membership and its open freezes; yoga plans and other people's plans stay.
    [SqlTrainerFact]
    public async Task Hire_ends_only_the_hired_accounts_gym_memberships()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service; var request = TrainerTestDatabase.Request;
        var member = await AddUser(db, "gym-member", request.Email, request.PhoneNumber, "Member");
        var friend = await AddUser(db, "gym-friend", "friend@example.test", "0900000031", "Member");
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var gym = await AddMembership(db, member.UserId, ComponentType.GYM, MembershipStatus.Frozen, today.AddDays(20));
        var yoga = await AddMembership(db, member.UserId, ComponentType.YOGA, MembershipStatus.Active, today.AddDays(20));
        var others = await AddMembership(db, friend.UserId, ComponentType.GYM, MembershipStatus.Active, today.AddDays(20));
        db.Add(new MembershipFreeze
        {
            MemberMembershipId = gym.Id,
            RequestedByUserId = member.UserId,
            RequestStatus = FreezeRequestStatus.Active,
            RequestedStartDate = today,
            RequestedEndDate = today.AddDays(5)
        });
        await db.SaveChangesAsync();

        TrainerTestDatabase.Success(await service.Submit(request with
        {
            AcknowledgeMembershipEnd = true, AcknowledgedGymMembershipIds = [gym.Id]
        }, member.UserId, default));
        db.ChangeTracker.Clear();
        var application = await db.TrainerApplications.SingleAsync();
        Assert.Equal(gym.Id, Assert.Single(application.AcknowledgedGymMembershipIds!));
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", "Interview completed"), "manager", default));
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Hire", "Verified", "Senior", member.UserId), "manager", default));

        db.ChangeTracker.Clear();
        Assert.Equal(MembershipStatus.Cancelled, (await db.MemberMemberships.SingleAsync(m => m.Id == gym.Id)).MembershipStatus);
        Assert.Equal(FreezeRequestStatus.Cancelled, (await db.MembershipFreezes.SingleAsync(f => f.MemberMembershipId == gym.Id)).RequestStatus);
        Assert.Equal(MembershipStatus.Active, (await db.MemberMemberships.SingleAsync(m => m.Id == yoga.Id)).MembershipStatus);
        Assert.Equal(MembershipStatus.Active, (await db.MemberMemberships.SingleAsync(m => m.Id == others.Id)).MembershipStatus);
        var notice = await db.Notifications.SingleAsync(n => n.RecipientUserId == member.UserId && n.NotificationType == "TrainerRoleGranted");
        Assert.Contains("Trainer Access", notice.Message);
        Assert.Contains("Yoga và PT vẫn tính phí riêng", notice.Message);
    }

    // An unpaid gym order for the applicant blocks the hire: paying it afterwards would create a gym membership nobody can use.
    [SqlTrainerFact]
    public async Task Hire_is_blocked_while_the_applicant_has_an_unpaid_gym_order()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service; var request = TrainerTestDatabase.Request;
        var member = await AddUser(db, "gym-buyer", request.Email, request.PhoneNumber, "Member");
        TrainerTestDatabase.Success(await service.Submit(request with { AcknowledgeMembershipEnd = true }, member.UserId, default));
        var application = await db.TrainerApplications.SingleAsync();
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", "Interview completed"), "manager", default));
        var package = new Package
        {
            Name = "Gym",
            Price = 100_000m,
            PackageStatus = PackageStatus.Active,
            Components = [new PackageComponent { ComponentType = ComponentType.GYM, DurationDays = 30 }]
        };
        var order = new Order
        {
            PurchaserUserId = member.UserId,
            OrderNumber = "ORD-TEST-PENDING",
            Items = [new OrderItem { Package = package, BeneficiaryUserId = member.UserId, PackageNameSnapshot = "Gym", UnitPriceSnapshot = 100_000m }]
        };
        db.Add(order); await db.SaveChangesAsync();

        var hire = new ReviewTrainerApplicationRequest("Hire", "Verified", "Senior", member.UserId);
        Assert.Equal("TRAINER_MEMBER_PENDING_ORDER", (await service.Review(application.Id, hire, "manager", default)).ErrorCode);
        Assert.Equal(["Member"], await db.ApplicationUserRoles.Where(x => x.UserId == member.UserId).Select(x => x.Role.RoleName).ToListAsync());

        await db.Orders.Where(o => o.Id == order.Id).ExecuteUpdateAsync(u => u.SetProperty(o => o.OrderStatus, OrderStatus.Expired));
        TrainerTestDatabase.Success(await service.Review(application.Id, hire, "manager", default));
    }

    // A member who still learns under a PT contract can be hired; the contract keeps running.
    [SqlTrainerFact]
    public async Task Hire_succeeds_while_the_matching_member_still_has_a_PT_contract()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service; var request = TrainerTestDatabase.Request;
        TrainerTestDatabase.Success(await service.Submit(request, null, default));
        var application = await db.TrainerApplications.SingleAsync();
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", "Interview completed"), "manager", default));
        var member = await AddUser(db, "member-pt", request.Email, "0900000030", "Member");
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE [PTPurchases] NOCHECK CONSTRAINT ALL");
        db.Add(new PTPurchase
        {
            MemberUserId = member.UserId,
            PTUserId = "manager",
            Status = PTPurchaseStatus.Active,
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30)
        });
        await db.SaveChangesAsync();

        TrainerTestDatabase.Success(await service.Review(application.Id, new("Hire", "Verified", "Senior", member.UserId), "manager", default));
        db.ChangeTracker.Clear();
        Assert.Single(await db.TrainerProfiles.ToListAsync());
        Assert.Equal(["PT"], await db.ApplicationUserRoles.Where(r => r.UserId == member.UserId)
            .Select(r => r.Role.RoleName).ToListAsync());
        Assert.Equal(PTPurchaseStatus.Active, (await db.PTPurchases.SingleAsync(p => p.MemberUserId == member.UserId)).Status);
    }

    // UC 3.2 steps 3 and 5: date filter; the interview can be recorded only once.
    [SqlTrainerFact]
    public async Task A_second_interview_is_refused_and_the_list_filters_by_date()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service;
        TrainerTestDatabase.Success(await service.Submit(TrainerTestDatabase.Request, null, default));
        var application = await db.TrainerApplications.SingleAsync();
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        TrainerTestDatabase.Success(await service.Review(application.Id, new("Interview", "First round"), "manager", default));
        Assert.Equal("TRAINER_INTERVIEW_ALREADY_RECORDED", (await service.Review(application.Id,
            new("Interview", "Second round"), "manager", default)).ErrorCode);
        var notes = TrainerTestDatabase.Success(await service.Application(application.Id, "manager", default)).InterviewNote!;
        Assert.Contains("First round", notes);
        Assert.DoesNotContain("Second round", notes);

        var now = DateTime.UtcNow;
        Assert.Single(TrainerTestDatabase.Success(await service.Applications(new(From: now.AddHours(-1), To: now.AddHours(1)), "manager", default)).Items);
        Assert.Empty(TrainerTestDatabase.Success(await service.Applications(new(From: now.AddHours(1)), "manager", default)).Items);
        Assert.Empty(TrainerTestDatabase.Success(await service.Applications(new(To: now.AddHours(-1)), "manager", default)).Items);
    }

    // UC 3.4 step 3: gender and minimum-rating filters; the rating counts only PT contract reviews (UC 4.10, GBR-108).
    [SqlTrainerFact]
    public async Task Directory_filters_by_gender_and_by_average_PT_review_rating()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service;
        var hired = await fixture.Hire();
        TrainerTestDatabase.Success(await service.Setup(new(await fixture.SetupToken(hired.Id), "TestPassword1!"), default));
        var coachA = await db.TrainerProfiles.SingleAsync();
        (await db.PhysicalProfiles.SingleAsync(p => p.MemberUserId == coachA.PTUserId)).Gender = "Male";
        coachA.Level = TrainerLevel.Senior;
        coachA.AcceptingNewMembers = false;
        var userB = await AddUser(db, "coach-b", "coach-b@example.test", "0900000070", "PT");
        db.PhysicalProfiles.Add(new PhysicalProfile { MemberUserId = userB.UserId, Gender = "Female" });
        var coachB = new TrainerProfile
        {
            PTUserId = userB.UserId,
            Specialty = "Mobility",
            TrainerRoleId = coachA.TrainerRoleId,
            Level = TrainerLevel.Junior,
            IsActive = true,
            AcceptingNewMembers = true
        };
        db.Add(coachB);
        var member = await AddUser(db, "member", "member@example.test", "0900000060", "Member");
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE [PTPurchases] NOCHECK CONSTRAINT ALL");
        PTPurchase Contract(string trainer) => new() { MemberUserId = member.UserId, PTUserId = trainer, Status = PTPurchaseStatus.Expired };
        var contracts = new[] { Contract(coachA.PTUserId), Contract(coachA.PTUserId), Contract(userB.UserId) };
        db.AddRange(contracts);
        await db.SaveChangesAsync();
        TrainerReview Review(string trainer, int? contract, int rating) => new()
        {
            PTPurchaseId = contract,
            TrainerUserId = trainer,
            MemberUserId = member.UserId,
            Rating = rating,
            Comment = "Review",
            ReviewStatus = TrainerReviewStatus.Approved,
            IsVisible = true
        };
        db.AddRange(Review(coachA.PTUserId, contracts[0].Id, 5), Review(coachA.PTUserId, contracts[1].Id, 4),
            Review(userB.UserId, contracts[2].Id, 3),
            // Gym feedback without a PT contract must not lower coach A's rating.
            Review(coachA.PTUserId, null, 1));
        await db.SaveChangesAsync();

        async Task<string[]> Find(TrainerSearch search) =>
            TrainerTestDatabase.Success(await service.Search(search, default)).Items.Select(x => x.UserId).Order().ToArray();
        var all = TrainerTestDatabase.Success(await service.Search(new(), default)).Items;
        Assert.Equal(4.5m, all.Single(x => x.UserId == coachA.PTUserId).AverageRating);
        Assert.Equal(3m, all.Single(x => x.UserId == userB.UserId).AverageRating);
        Assert.Equal([coachA.PTUserId], await Find(new(Gender: "Male")));
        Assert.Equal([userB.UserId], await Find(new(Gender: "Female")));
        Assert.Empty(await Find(new(Gender: "Other")));
        Assert.Equal([coachA.PTUserId], await Find(new(MinimumRating: 4)));
        Assert.Equal(new[] { coachA.PTUserId, userB.UserId }.Order().ToArray(), await Find(new(MinimumRating: 3)));
        Assert.Empty(await Find(new(MinimumRating: 5)));
        Assert.Empty(await Find(new(Gender: "Female", MinimumRating: 4)));
        Assert.Equal([userB.UserId], await Find(new(Gender: "Female", MinimumRating: 3)));

        var forPackage = TrainerTestDatabase.Success(await service.Search(
            new(TrainerRole: "PT", Level: "Junior", AcceptingNewMembers: true, PageSize: 1), default));
        Assert.Equal(1, forPackage.TotalCount);
        Assert.Equal(userB.UserId, Assert.Single(forPackage.Items).UserId);
        Assert.Equal([coachA.PTUserId], await Find(new(Level: "Senior")));
        Assert.Equal([coachA.PTUserId], await Find(new(AcceptingNewMembers: false)));
    }

    // UC 3.4 step 7: a frozen contract still shows 'View My PT Schedule'.
    [SqlTrainerFact]
    public async Task Member_with_a_frozen_contract_still_reaches_the_PT_schedule()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service;
        var hired = await fixture.Hire();
        TrainerTestDatabase.Success(await service.Setup(new(await fixture.SetupToken(hired.Id), "TestPassword1!"), default));
        var profile = await db.TrainerProfiles.SingleAsync();
        var member = await AddUser(db, "member", "member@example.test", "0900000060", "Member");
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE [PTPurchases] NOCHECK CONSTRAINT ALL");
        var contract = new PTPurchase
        {
            MemberUserId = member.UserId,
            PTUserId = profile.PTUserId,
            Status = PTPurchaseStatus.Frozen,
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30)
        };
        db.Add(contract);
        await db.SaveChangesAsync();
        Assert.True(TrainerTestDatabase.Success(await service.Public(profile.Id, default, member.UserId)).HasActivePTContract);
        contract.Status = PTPurchaseStatus.Expired;
        await db.SaveChangesAsync();
        Assert.False(TrainerTestDatabase.Success(await service.Public(profile.Id, default, member.UserId)).HasActivePTContract);
    }

    // UC 3.1 step 11 / UC 3.2 step 10.1: a failed send keeps the data and queues a retry.
    [SqlTrainerFact]
    public async Task Failed_email_stays_queued_for_retry_without_touching_the_application()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        TrainerTestDatabase.Success(await fixture.Service.Submit(TrainerTestDatabase.Request, null, default));
        var application = await fixture.Db.TrainerApplications.SingleAsync();
        var services = new ServiceCollection();
        services.AddDbContext<VfmsDbContext>(options => options.UseSqlServer(fixture.Db.Database.GetConnectionString()));
        services.AddSingleton<IEmailService>(new FailingTrainerEmail());
        services.AddScoped<ITrainerService>(sp => fixture.CreateService(sp.GetRequiredService<VfmsDbContext>()));
        await using var provider = services.BuildServiceProvider();
        using var worker = new TrainerEmailWorker(provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<TrainerEmailWorker>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await worker.StartAsync(default);
        try
        {
            while (true)
            {
                var json = await fixture.Db.TrainerApplications.AsNoTracking().Where(x => x.Id == application.Id)
                    .Select(x => x.EmailQueueJson).SingleAsync(timeout.Token);
                var receipt = JsonSerializer.Deserialize<List<TrainerQueuedEmail>>(json)!.Single();
                if (receipt.Attempts > 0)
                {
                    Assert.Null(receipt.SentAt);
                    Assert.NotEmpty(receipt.ProtectedBody);
                    Assert.True(receipt.NextAttemptAt > DateTime.UtcNow);
                    break;
                }
                await Task.Delay(50, timeout.Token);
            }
        }
        finally
        {
            await worker.StopAsync(default);
        }
        var stored = await fixture.Db.TrainerApplications.AsNoTracking().SingleAsync();
        Assert.Equal((TrainerApplicationStatus.Pending, application.TrackingCode), (stored.ApplicationStatus, stored.TrackingCode));
    }

    private sealed class FailingTrainerEmail : IEmailService
    {
        public bool IsConfigured => true;
        public Task SendAsync(string recipient, string subject, string textBody, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Gateway offline");
    }

    [SqlTrainerFact]
    public async Task Expired_setup_link_notifies_managers_once_per_link()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service;
        var hired = await fixture.Hire();
        Assert.Equal(0, TrainerTestDatabase.Success(await service.NotifyExpiredSetupLinks(default)));

        var user = await db.ApplicationUsers.SingleAsync(x => x.UserId == hired.HiredUserId);
        user.PasswordSetupExpiresAt = DateTime.UtcNow.AddMinutes(-1); await db.SaveChangesAsync();
        Assert.Equal(1, TrainerTestDatabase.Success(await service.NotifyExpiredSetupLinks(default)));
        Assert.Equal(0, TrainerTestDatabase.Success(await service.NotifyExpiredSetupLinks(default)));
        Assert.Equal(1, await db.Notifications.CountAsync(n => n.RecipientUserId == "manager" && n.NotificationType == "TrainerSetupLinkExpired"));
    }

    [SqlTrainerFact]
    public async Task Banned_bio_lists_offending_words_and_reviews_show_member_name()
    {
        await using var fixture = new TrainerTestDatabase(); await fixture.Initialize();
        var db = fixture.Db; var service = fixture.Service;
        var hired = await fixture.Hire();
        TrainerTestDatabase.Success(await service.Setup(new(await fixture.SetupToken(hired.Id), "TestPassword1!"), default));
        var profile = await db.TrainerProfiles.SingleAsync();
        db.Add(new BannedWordList { Word = "scam", CreatedByUserId = "manager" });
        var member = await AddUser(db, "member", "member@example.test", "0900000060", "Member");
        // The membership graph is irrelevant here; the review only needs a PT contract row (GBR-108).
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE [PTPurchases] NOCHECK CONSTRAINT ALL");
        var contract = new PTPurchase { MemberUserId = member.UserId, PTUserId = profile.PTUserId, Status = PTPurchaseStatus.Expired };
        db.Add(contract);
        await db.SaveChangesAsync();
        db.Add(new TrainerReview
        {
            PTPurchaseId = contract.Id,
            TrainerUserId = profile.PTUserId,
            MemberUserId = member.UserId,
            Rating = 5,
            Comment = "Great coach",
            ReviewStatus = TrainerReviewStatus.Approved,
            IsVisible = true
        });
        // Gym feedback (no PT contract) that once landed on a trainer must not count for that trainer.
        db.Add(new TrainerReview
        {
            TrainerUserId = profile.PTUserId,
            MemberUserId = member.UserId,
            Rating = 1,
            Comment = "Gym feedback",
            ReviewStatus = TrainerReviewStatus.Approved,
            IsVisible = true
        });
        await db.SaveChangesAsync();

        var rejected = await service.Update(new("Not a SCAM coach"), profile.PTUserId, default);
        Assert.Equal(TrainerContentRules.RejectedCode, rejected.ErrorCode);
        Assert.Equal(["scam"], TrainerContentRules.ProhibitedWords(rejected.ErrorCode, rejected.ErrorMessage));

        var detail = TrainerTestDatabase.Success(await service.Public(profile.Id, default));
        var review = Assert.Single(detail.Reviews);
        Assert.Equal("member", review.MemberName);
        Assert.Equal(5, detail.Profile.AverageRating);

        // GBR-66: a recruitment application is screened when submitted, not first at Hire.
        var applications = await db.TrainerApplications.CountAsync();
        var banned = await service.Submit(TrainerTestDatabase.Request with
        { Email = "other@example.test", PhoneNumber = "0900000061", Specialty = "Scam coaching" }, null, default);
        Assert.Equal(["scam"], TrainerContentRules.ProhibitedWords(banned.ErrorCode, banned.ErrorMessage));
        Assert.Equal(applications, await db.TrainerApplications.CountAsync());
    }
}
