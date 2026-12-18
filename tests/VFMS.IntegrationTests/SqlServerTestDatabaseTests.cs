using Microsoft.EntityFrameworkCore;
using VFMS.Domain.Entities;
using Xunit.Abstractions;

namespace VFMS.IntegrationTests;

public sealed class SqlServerTestDatabaseTests(SqlServerTestDatabase database, ITestOutputHelper output)
    : IClassFixture<SqlServerTestDatabase>
{
    [Fact]
    public async Task ResetClearsRenewalsAcrossConnectionsAndPreservesSqlServerMigrations()
    {
        await database.ResetAsync();
        await using var db = database.Context();
        Assert.True(db.Database.IsSqlServer());
        var server = await db.Database.SqlQueryRaw<string>(
            "SELECT CONVERT(nvarchar(128), SERVERPROPERTY('ProductVersion')) AS [Value]").SingleAsync();
        var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.NotEmpty(migrations);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        output.WriteLine($"{db.Database.ProviderName}, SQL Server {server}, {migrations.Length} migrations, latest {migrations[^1]}");

        db.Add(new ApplicationUser
        {
            UserId = "renewing", Gym = new Gym { GymName = "Test gym" },
            Email = "renewing@example.test", PhoneNumber = "0901000012", FullName = "Test member"
        });
        var original = TestSeed.Membership("renewing");
        db.Add(original);
        await db.SaveChangesAsync();
        var renewal = TestSeed.Membership("renewing");
        renewal.OrderItem.RenewedFromMembershipId = original.Id;
        db.Add(renewal);
        await db.SaveChangesAsync();

        await using var observer = database.Context();
        Assert.Equal(2, await observer.MemberMemberships.CountAsync());
        await database.ResetAsync();
        Assert.False(await observer.OrderItems.AnyAsync());
        Assert.False(await observer.MemberMemberships.AnyAsync());
        Assert.False(await observer.ApplicationUsers.IgnoreQueryFilters().AnyAsync());
        Assert.Equal(migrations, (await observer.Database.GetAppliedMigrationsAsync()).ToArray());
    }
}
