using Microsoft.EntityFrameworkCore;
using VFMS.Domain.Entities;
using VFMS.Infrastructure.Data;
using VFMS.Infrastructure.Repositories;

namespace VFMS.IntegrationTests;

public sealed class MembershipPaymentTransactionTests
{
    [SqlServerMigrationFact]
    public async Task SettlementRetriesTheEntireDeadlockVictimWithoutReplayingTrackedWrites()
    {
        await using var database = await LegacySchemaMigrationTests.DisposableMigrationDatabase.CreateAsync();
        await using var first = database.Context();
        await using var second = database.Context();
        await first.Database.EnsureCreatedAsync();
        var a = new Gym { GymName = "A" };
        var b = new Gym { GymName = "B" };
        first.Gyms.AddRange(a, b);
        await first.SaveChangesAsync();
        first.ChangeTracker.Clear();

        // Force a real SQL 1205 using two disposable rows. The retry must see the other
        // transaction's committed state and must not flush the previous attempt's staged insert.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        var firstLocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondLocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var settlement = new MembershipPurchaseRepository(first).ExecuteInSerializableTransactionAsync(async () =>
        {
            if (++attempts == 1)
            {
                await first.Database.ExecuteSqlRawAsync("SET DEADLOCK_PRIORITY LOW;", ct);
                await RenameAsync(first, a.Id, "A temporary");
                first.Gyms.Add(new Gym { GymName = "Must never be saved" });
                firstLocked.SetResult();
                await secondLocked.Task.WaitAsync(ct);
                await RenameAsync(first, b.Id, "B temporary");
            }

            Assert.Empty(first.ChangeTracker.Entries());
            var current = await first.Gyms.SingleAsync(g => g.Id == a.Id, ct);
            Assert.Equal("A committed", current.GymName);
            current.GymName = "A retried";
            await first.SaveChangesAsync(ct);
            return current.Id;
        }, ct, retryDeadlocks: true);
        await Task.WhenAll(settlement, CommitOtherTransaction());
        Assert.Equal(2, attempts);
        Assert.Equal(a.Id, await settlement);
        await using var verify = database.Context();
        Assert.Equal(["A retried", "B committed"], await verify.Gyms.OrderBy(g => g.Id).Select(g => g.GymName).ToArrayAsync(ct));

        async Task CommitOtherTransaction()
        {
            await using var tx = await second.Database.BeginTransactionAsync(ct);
            await RenameAsync(second, b.Id, "B committed");
            secondLocked.SetResult();
            await firstLocked.Task.WaitAsync(ct);
            await RenameAsync(second, a.Id, "A committed");
            await tx.CommitAsync(ct);
        }

        Task RenameAsync(VfmsDbContext context, int id, string name) =>
            context.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.Gyms WITH (ROWLOCK) SET GymName = {name} WHERE Id = {id};", ct);
    }
}
