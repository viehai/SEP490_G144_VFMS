using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VFMS.Domain.Enums;

namespace VFMS.IntegrationTests;

public sealed class VoucherGrantMigrationTests
{
    [SqlServerMigrationFact]
    public async Task UpgradeKeepsLegacyPromotionAndCreatesNoEntitlements()
    {
        await using var isolated = await LegacySchemaMigrationTests.DisposableMigrationDatabase.CreateAsync();
        await using var db = isolated.Context();
        await db.GetService<IMigrator>().MigrateAsync("20261124035956_LinkFeedbackToPackage");
        var gymId = await isolated.InsertNovemberGymAsync("Migration");
        await isolated.ExecuteAsync("""
            INSERT dbo.ApplicationUsers
                (UserId, GymId, Id, FullName, Email, PhoneNumber, PasswordHash, AccountStatus, IsBanned, CreatedAt, UpdatedAt, IsDeleted)
            VALUES ('legacy-manager', @gymId, 0, N'Legacy', 'legacy@example.test', '0907000123', 'unused', 'Active',
                    0, SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
            INSERT dbo.Vouchers (Code, Name, DiscountType, DiscountValue, StartAt, EndAt, MaxRedemptions,
                MaxRedemptionsPerUser, VoucherStatus, CreatedByUserId, CreatedAt, UpdatedAt, IsDeleted)
            VALUES ('OLD', 'Existing offer', 'FIXED', 12000, GETUTCDATE(), DATEADD(day,7,GETUTCDATE()),
                20, 2, 'Active', 'legacy-manager', GETUTCDATE(), GETUTCDATE(), 0);
            """, new SqlParameter("@gymId", gymId));
        await db.Database.MigrateAsync();
        var legacy = await db.Vouchers.AsNoTracking().SingleAsync(x => x.Code == "OLD");
        Assert.Equal(VoucherAudience.AllCustomers, legacy.Audience);
        Assert.Equal(2, legacy.MaxRedemptionsPerUser);
        Assert.Equal(12000m, legacy.DiscountValue);
        Assert.Null(legacy.NewCustomerDuration);
        Assert.Null(legacy.NewCustomerUnit);
        Assert.Empty(await db.VoucherGrants.ToListAsync());
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
