using Microsoft.EntityFrameworkCore;
using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Contracts.Common;
using VFMS.Contracts.Consultations;
using VFMS.Contracts.SystemAdministration;
using VFMS.Domain.Entities;
using VFMS.Infrastructure.Data;
using VFMS.Infrastructure.Repositories;

namespace VFMS.IntegrationTests;

public sealed class ConsultationPersistenceTests(SqlServerTestDatabase testDb) : IClassFixture<SqlServerTestDatabase>, IAsyncLifetime
{
    private const string CustomerUserId = "consultation-customer";
    private const string ManagerUserId = "consultation-manager";

    public async Task InitializeAsync()
    {
        await testDb.ResetAsync();

        await using var db = CreateContext();
        var gym = new Gym { GymName = "Consultation test gym" };
        var customer = new ApplicationUser
        {
            UserId = CustomerUserId,
            Gym = gym,
            Email = "customer@example.com",
            PhoneNumber = "0900000041",
            FullName = "Nguyen Van A",
            PasswordHash = "test"
        };
        var manager = new ApplicationUser
        {
            UserId = ManagerUserId,
            Gym = gym,
            Email = "manager@example.com",
            PhoneNumber = "0900000042",
            FullName = "Manager",
            PasswordHash = "test"
        };
        db.ConsultationConversations.Add(new()
        {
            CustomerUserId = CustomerUserId,
            CustomerUser = customer,
            Subject = "Tu van",
            Messages =
            [
                new ConsultationMessage
                {
                    SenderUserId = CustomerUserId,
                    SenderUser = customer,
                    Content = "Can tu van",
                    IsRead = false
                }
            ]
        });
        db.ApplicationUsers.Add(manager);
        await db.SaveChangesAsync();

        customer.IsDeleted = true;
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ManagerCanReplyAndCustomerNameRemainsAvailableForSoftDeletedAccount()
    {
        await using var db = CreateContext();
        var service = new ConsultationService(new ConsultationRepository(db), new AllowedBannedWordService());

        var result = await service.SendAsync(
            1, new ConsultationSendRequest("Da gui loi nhan"), ManagerUserId, isManager: true);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.NotNull(result.Data);
        Assert.Equal("Nguyen Van A", result.Data.CustomerName);
        Assert.Equal(2, result.Data.Messages.Count);
        Assert.Contains(result.Data.Messages, message =>
            message.SenderUserId == ManagerUserId && message.Content == "Da gui loi nhan");
    }

    private VfmsDbContext CreateContext() => testDb.Context();

    private sealed class AllowedBannedWordService : IBannedWordService
    {
        public Task<IReadOnlyList<string>> FindBannedWordsAsync(
            string? text, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<Result<PagedResponse<BannedWordResponse>>> GetWordsAsync(
            BannedWordListRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Result<BannedWordResponse>> GetWordAsync(
            int id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Result<BannedWordResponse>> CreateAsync(
            BannedWordRequest request, string actorUserId, string? ipAddress,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Result<BannedWordResponse>> UpdateAsync(
            int id, BannedWordRequest request, string actorUserId, string? ipAddress,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Result<BannedWordResponse>> SetActiveAsync(
            int id, bool isActive, string actorUserId, string? ipAddress,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
