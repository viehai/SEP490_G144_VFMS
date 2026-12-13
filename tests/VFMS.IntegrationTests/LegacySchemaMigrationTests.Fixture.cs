using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VFMS.Infrastructure.Data;

namespace VFMS.IntegrationTests;

public sealed partial class LegacySchemaMigrationTests
{
    private static async Task<(int FreezeId, DateOnly MembershipEnd)> SeedLegacyDatabaseAsync(DisposableMigrationDatabase database)
    {
        await using (var context = database.Context())
            await context.GetService<IMigrator>().MigrateAsync(BeforeLifecycle);
        await database.ExecuteAsync("""
            CREATE TABLE dbo.MembershipFreezeDocuments
            (
                Id uniqueidentifier NOT NULL CONSTRAINT PK_MembershipFreezeDocuments PRIMARY KEY,
                FileName nvarchar(256) NOT NULL,
                ContentType nvarchar(100) NOT NULL,
                Size bigint NOT NULL,
                Content varbinary(max) NOT NULL,
                CreatedAt datetime2 NOT NULL
            );
            ALTER TABLE dbo.MembershipFreezes ADD SupportingDocumentId uniqueidentifier NULL;
            """);
        // Compile FK/index DDL only after the legacy Guid column exists in SQL Server metadata.
        await database.ExecuteAsync("""
            ALTER TABLE dbo.MembershipFreezes ADD CONSTRAINT FK_MembershipFreezes_MembershipFreezeDocuments_SupportingDocumentId
                FOREIGN KEY (SupportingDocumentId) REFERENCES dbo.MembershipFreezeDocuments(Id);
            CREATE UNIQUE INDEX IX_MembershipFreezes_SupportingDocumentId
                ON dbo.MembershipFreezes(SupportingDocumentId) WHERE SupportingDocumentId IS NOT NULL;
            CREATE INDEX IX_MembershipFreezes_RequestStatus_RequestedEndDate_Id
                ON dbo.MembershipFreezes(RequestStatus,RequestedEndDate,Id);
            CREATE INDEX IX_MembershipFreezes_RequestStatus_RequestedStartDate_Id
                ON dbo.MembershipFreezes(RequestStatus,RequestedStartDate,Id);
            ALTER TABLE dbo.Packages ADD AccessLevel nvarchar(100) NULL, IncludedFeatures nvarchar(max) NULL;
            INSERT INTO dbo.__EFMigrationsHistory(MigrationId,ProductVersion)
                VALUES(N'20261113020305_CompleteMembershipFreezeLifecycle',N'8.0.10');
            """);
        await database.ExecuteAsync("""
            INSERT INTO dbo.MembershipFreezeDocuments(Id,FileName,ContentType,Size,Content,CreatedAt)
            VALUES(@id,N'legacy-certificate.pdf',N'application/pdf',@size,@content,'2026-11-12T08:00:00');
            """, new SqlParameter("@id", DocumentId), new SqlParameter("@size", DocumentBytes.LongLength),
            new SqlParameter("@content", DocumentBytes));

        // Seed the deployed November schema directly. In particular, PaymentTransactions
        // still requires UserId here and MembershipFreezes only has the document FK.
        var end = new DateOnly(2026, 12, 7);
        var freezeId = await database.ScalarAsync<int>("""
            DECLARE @now datetime2 = '2026-11-01T08:00:00', @user nvarchar(128) = N'migration-member';
            INSERT dbo.Gyms (GymName, IsAcceptingMembers, CreatedAt, UpdatedAt, IsDeleted)
            VALUES (N'Migration regression gym', 1, @now, @now, 0);
            DECLARE @gym int = SCOPE_IDENTITY();
            INSERT dbo.ApplicationUsers
                (UserId, GymId, Id, FullName, Email, PhoneNumber, PasswordHash, AccountStatus, IsBanned, CreatedAt, UpdatedAt, IsDeleted)
            VALUES (@user, @gym, 0, N'Migration member', 'migration-member@example.test', '0900000031', 'test-only', 'Active', 0, @now, @now, 0);
            INSERT dbo.Packages (Name, Price, PackageStatus, CreatedAt, UpdatedAt, IsDeleted)
            VALUES (N'Current package name', 500000, 'Active', @now, @now, 0);
            DECLARE @plan int = SCOPE_IDENTITY();
            INSERT dbo.PackageComponents (PackageId, ComponentType, DurationDays, AllowFreeze, CreatedAt, UpdatedAt, IsDeleted)
            VALUES (@plan, 'GYM', 30, 1, @now, @now, 0);
            DECLARE @component int = SCOPE_IDENTITY();
            INSERT dbo.Orders (PurchaserUserId, OrderNumber, Channel, OrderStatus, CompletedAt, CreatedAt, UpdatedAt, IsDeleted)
            VALUES (@user, 'LEGACY-MIGRATION-ORDER', 'Online', 'Paid', @now, @now, @now, 0);
            DECLARE @orderId int = SCOPE_IDENTITY();
            INSERT dbo.PaymentTransactions
                (OrderId, UserId, GatewayName, GatewayTransactionReference, PaymentMethod, PaymentStatus,
                 AmountDue, AmountReceived, PaidAt, CreatedAt, UpdatedAt, IsDeleted)
            VALUES (@orderId, @user, 'SePay', 'legacy-migration-payment', 'VietQR', 'Paid', 500000, 500000, @now, @now, @now, 0);
            DECLARE @payment int = SCOPE_IDENTITY();
            INSERT dbo.Invoices (PaymentTransactionId, InvoiceNumber, IssuedAt, InvoiceStatus, CreatedAt, UpdatedAt, IsDeleted)
            VALUES (@payment, 'LEGACY-MIGRATION-INVOICE', @now, 'Issued', @now, @now, 0);
            -- ComponentTerms was serialized by the November checkout as a JSON array.
            DECLARE @terms nvarchar(max) = CONCAT(N'[{"Id":', @component, N',"Type":0,"Days":30,"Months":null,"SessionCount":null}]');
            INSERT dbo.OrderItems
                (OrderId, PackageId, BeneficiaryUserId, PackageNameSnapshot, UnitPriceSnapshot, ComponentTermsSnapshot,
                 CreatedAt, UpdatedAt, IsDeleted)
            VALUES (@orderId, @plan, @user, N'Legacy order snapshot', 500000, @terms, @now, @now, 0);
            DECLARE @item int = SCOPE_IDENTITY();
            INSERT dbo.MemberMemberships
                (OrderItemId, PackageComponentId, MemberUserId, MembershipStatus, StartDate, EndDate, TotalFrozenDays,
                 FreezeCount, CreatedAt, UpdatedAt, IsDeleted)
            VALUES (@item, @component, @user, 'Active', '20261101', @endDate, 7, 1, @now, @now, 0);
            DECLARE @membership int = SCOPE_IDENTITY();
            INSERT dbo.MembershipFreezes
                (MemberMembershipId, RequestedByUserId, ReviewedByUserId, RequestedStartDate, RequestedEndDate,
                 ActualStartDate, ActualEndDate, Reason, SupportingDocumentId, RequestStatus, ReviewNote, ReviewedAt,
                 AppliedExpiryExtensionDays, AppliedPolicySnapshot, CreatedAt, UpdatedAt, IsDeleted)
            VALUES (@membership, @user, @user, '20261103', '20261109', '20261103', '20261109', N'Legacy medical leave',
                    @document, 'Approved', N'Approved before upgrade', '2026-11-02T08:00:00',
                    7, N'Policy captured before upgrade', @now, @now, 0);
            DECLARE @freeze int = SCOPE_IDENTITY();
            INSERT dbo.AuditLogs
                (ActorUserId, AuditEntity, EntityId, ActionType, NewValue, OccurredAt, CreatedAt, UpdatedAt, IsDeleted)
            VALUES (@user, 'MembershipFreeze', @freeze, 'Update', N'Existing audit must remain', '2026-11-02T08:00:00', @now, @now, 0);
            SELECT @freeze;
            """, new SqlParameter("@document", DocumentId), new SqlParameter("@endDate", end.ToDateTime(TimeOnly.MinValue)));
        return (freezeId, end);
    }

    internal sealed class DisposableMigrationDatabase : IAsyncDisposable
    {
        private const string Prefix = "VFMS_MigrationTest_";
        private readonly string _masterConnection;
        private readonly string _databaseName;
        public string ConnectionString { get; }

        private DisposableMigrationDatabase(string configuredConnection)
        {
            _databaseName = Prefix + Guid.NewGuid().ToString("N");
            var connection = new SqlConnectionStringBuilder(configuredConnection) { InitialCatalog = "master", Pooling = false };
            _masterConnection = connection.ConnectionString;
            connection.InitialCatalog = _databaseName;
            ConnectionString = connection.ConnectionString;
        }

        public static async Task<DisposableMigrationDatabase> CreateAsync()
        {
            var configured = SqlServerMigrationFactAttribute.ConfiguredConnection
                ?? throw new InvalidOperationException($"Set {SqlServerMigrationFactAttribute.ConnectionVariable} or VFMS_TEST_SQL to run disposable SQL Server tests.");
            var database = new DisposableMigrationDatabase(configured);
            await using var connection = new SqlConnection(database._masterConnection);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE [{database.VerifiedName()}]";
            await command.ExecuteNonQueryAsync();
            return database;
        }

        public VfmsDbContext Context() => new(new DbContextOptionsBuilder<VfmsDbContext>()
            .UseSqlServer(ConnectionString).Options);

        // These fixtures all start after trainer recruitment, before supplement pickup holds.
        public Task<int> InsertNovemberGymAsync(string name) => ScalarAsync<int>("""
            INSERT dbo.Gyms (GymName, IsAcceptingMembers, IsAcceptingTrainerApplications, CreatedAt, UpdatedAt, IsDeleted)
            OUTPUT INSERTED.Id VALUES (@name, 1, 1, SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
            """, new SqlParameter("@name", name));

        public async Task ExecuteAsync(string sql, params SqlParameter[] parameters)
        {
            await using var connection = new SqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddRange(parameters);
            await command.ExecuteNonQueryAsync();
        }

        public async Task<T> ScalarAsync<T>(string sql, params SqlParameter[] parameters)
        {
            await using var connection = new SqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddRange(parameters);
            return (T)(await command.ExecuteScalarAsync())!;
        }

        public async ValueTask DisposeAsync()
        {
            await using var connection = new SqlConnection(_masterConnection);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            var name = VerifiedName();
            command.CommandText = $"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]";
            await command.ExecuteNonQueryAsync();
        }

        private string VerifiedName()
        {
            if (!_databaseName.StartsWith(Prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(_databaseName[Prefix.Length..], "N", out _))
                throw new InvalidOperationException("Refusing to modify a database outside the migration-test namespace.");
            return _databaseName;
        }
    }
}

public sealed class SqlServerMigrationFactAttribute : FactAttribute
{
    public const string ConnectionVariable = "VFMS_TEST_SQLSERVER_CONNECTION";

    internal static string? ConfiguredConnection
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable(ConnectionVariable);
            if (!string.IsNullOrWhiteSpace(configured)) return configured;
            configured = Environment.GetEnvironmentVariable("VFMS_TEST_SQL");
            return string.IsNullOrWhiteSpace(configured) ? null : configured;
        }
    }

    public SqlServerMigrationFactAttribute()
    {
        if (ConfiguredConnection is null)
            Skip = $"Set {ConnectionVariable} or VFMS_TEST_SQL to run disposable SQL Server regressions.";
    }
}
