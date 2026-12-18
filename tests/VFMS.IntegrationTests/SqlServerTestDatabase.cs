using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using VFMS.Infrastructure.Data;

namespace VFMS.IntegrationTests;

/// <summary>
/// xUnit runs cases of a class sequentially. Each class owns a disposable, migrated SQL Server
/// database. Clear data before each case so HTTP requests and concurrent workers can commit normally.
/// </summary>
public sealed class SqlServerTestDatabase : IAsyncLifetime
{
    // Limit concurrent cold migrations of the full schema on local developer instances.
    private static readonly SemaphoreSlim MigrationSlots = new(2);
    private LegacySchemaMigrationTests.DisposableMigrationDatabase? database;
    private string resetSql = null!;

    public string ConnectionString { get; private set; } = null!;
    private DbContextOptions<VfmsDbContext> Options { get; set; } = null!;
    public VfmsDbContext Context() => new(Options);

    internal static string ServerConnection
    {
        get
        {
            foreach (var key in new[] { "VFMS_TEST_SQLSERVER_CONNECTION", "VFMS_TEST_SQL" })
                if (Environment.GetEnvironmentVariable(key) is { } value && !string.IsNullOrWhiteSpace(value))
                    return value;
            if (OperatingSystem.IsWindows())
                return @"Server=(localdb)\MSSQLLocalDB;Integrated Security=True;TrustServerCertificate=True";
            throw new InvalidOperationException("Set VFMS_TEST_SQLSERVER_CONNECTION to a SQL Server test instance with permission to create disposable databases.");
        }
    }

    public async Task InitializeAsync()
    {
        await MigrationSlots.WaitAsync();
        try
        {
            database = await LegacySchemaMigrationTests.DisposableMigrationDatabase.CreateAsync();
            ConnectionString = new SqlConnectionStringBuilder(database.ConnectionString) { Pooling = true }.ConnectionString;
            Options = new DbContextOptionsBuilder<VfmsDbContext>().UseSqlServer(ConnectionString).Options;
            await using var db = Context();
            await db.Database.MigrateAsync();
            resetSql = BuildResetSql(db);
        }
        finally
        {
            MigrationSlots.Release();
        }
    }

    // The migration history is outside the application model. Remove children before parents,
    // leaving foreign keys, uniqueness, collation and check constraints enabled throughout.
    private static string BuildResetSql(VfmsDbContext db)
    {
        var remaining = db.Model.GetRelationalModel().Tables.ToHashSet();
        // Rollback tests inject a failing check on new writes only. Remove it even after a failed test.
        var commands = new List<string>
        {
            """
            DECLARE @drop nvarchar(max) = (
                SELECT N'ALTER TABLE dbo.' + QUOTENAME(OBJECT_NAME(parent_object_id)) +
                       N' DROP CONSTRAINT CK_TestWriteFailure'
                FROM sys.check_constraints WHERE name = N'CK_TestWriteFailure');
            IF @drop IS NOT NULL EXEC sys.sp_executesql @drop;
            -- Break the optional renewal link before deleting memberships and their order items.
            UPDATE dbo.OrderItems SET RenewedFromMembershipId = NULL WHERE RenewedFromMembershipId IS NOT NULL;
            """
        };
        while (remaining.Count > 0)
        {
            var leaves = remaining.Where(table => !table.ReferencingForeignKeyConstraints
                .Any(fk => fk.Table != table && remaining.Contains(fk.Table)
                    && !(fk.Table.Name == "OrderItems" && fk.PrincipalTable.Name == "MemberMemberships"))).ToArray();
            if (leaves.Length == 0)
                throw new InvalidOperationException("Circular foreign keys in test schema: " +
                    string.Join(", ", remaining.Select(t => t.Name)));
            foreach (var table in leaves)
            {
                commands.Add($"DELETE FROM [{table.Schema ?? "dbo"}].[{table.Name}];");
                remaining.Remove(table);
            }
        }
        return string.Join(Environment.NewLine, commands);
    }

    public async Task ResetAsync()
    {
        await using var db = Context();
        await db.Database.ExecuteSqlRawAsync(resetSql);
    }

    public async Task DisposeAsync()
    {
        if (database is null) return;
        using var connection = new SqlConnection(ConnectionString);
        SqlConnection.ClearPool(connection);
        await database.DisposeAsync();
    }
}
