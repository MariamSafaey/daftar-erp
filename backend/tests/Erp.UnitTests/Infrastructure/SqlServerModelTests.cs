using Erp.Application.Common.Interfaces;
using Erp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Erp.UnitTests.Infrastructure;

/// <summary>
/// The suite otherwise runs on the in-memory provider, which has no schema at all. These tests build the
/// model against the SQL Server provider (no server needed) so the parts that only exist in a real
/// database, the migrations and the SQL Server specific rules, are covered too.
/// </summary>
public class SqlServerModelTests
{
    private const string ConnectionString =
        "Server=localhost,1433;Database=ErpDb;User Id=sa;Password=Not_used_123;TrustServerCertificate=True;Encrypt=False";

    private sealed class NoUser : ICurrentUserService
    {
        public Guid? UserId => null;
        public string? Email => null;
        public bool IsAuthenticated => false;
        public string? IpAddress => null;
        public string? TraceId => null;
        public IReadOnlyCollection<string> Roles => Array.Empty<string>();
        public IReadOnlyCollection<string> Permissions => Array.Empty<string>();
        public bool HasPermission(string permission) => false;
    }

    private static AppDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(ConnectionString)
            .Options;

        return new AppDbContext(options, new NoUser(), TimeProvider.System);
    }

    [Fact]
    public void TheMigrationsAreTheInitialOneTheConcurrencyGuardsTheCeilingsAndTheReasonCodes()
    {
        using var context = NewContext();

        var migrations = context.Database.GetMigrations().ToList();

        // The list is pinned on purpose: a schema change must arrive as a reviewed migration, not as a
        // silently different model.
        Assert.Equal(6, migrations.Count);
        Assert.EndsWith("_InitialCreate", migrations[0]);
        Assert.EndsWith("_AddConcurrencyGuards", migrations[1]);
        Assert.EndsWith("_AddRoleApprovalCeilings", migrations[2]);
        Assert.EndsWith("_AddApprovalReasonCode", migrations[3]);
        Assert.EndsWith("_AddNotificationReasonCode", migrations[4]);
        Assert.EndsWith("_AddBranchProfile", migrations[5]);
    }

    [Fact]
    public void TheReasonCodeMigrationAddsACodeAndItsFactsToApprovalRequests()
    {
        using var context = NewContext();

        var script = context.GetService<IMigrator>().GenerateScript(
            options: MigrationsSqlGenerationOptions.Idempotent);

        Assert.Contains("ALTER TABLE [ApprovalRequests] ADD [ReasonCode] nvarchar(64) NULL", script);
        Assert.Contains("ALTER TABLE [ApprovalRequests] ADD [DetailsJson] nvarchar(2000) NULL", script);
        Assert.Contains("ALTER TABLE [Notifications] ADD [ReasonCode] nvarchar(64) NULL", script);
        Assert.Contains("ALTER TABLE [Notifications] ADD [DetailsJson] nvarchar(2000) NULL", script);
    }

    [Fact]
    public void TheBranchProfileMigrationAddsTheProfileColumnsAndTheBackfill()
    {
        using var context = NewContext();

        var script = context.GetService<IMigrator>().GenerateScript(
            options: MigrationsSqlGenerationOptions.Idempotent);

        Assert.Contains("ALTER TABLE [Branches] ADD [Latitude] float NULL", script);
        Assert.Contains("ALTER TABLE [Branches] ADD [Longitude] float NULL", script);
        Assert.Contains("ALTER TABLE [Branches] ADD [ManagerName] nvarchar(120) NULL", script);
        Assert.Contains("ALTER TABLE [Branches] ADD [WorkingHours] nvarchar(120) NULL", script);

        // The backfill travels with the schema change, so a database that already holds the two branches
        // comes out of the migration with them placed.
        Assert.Contains("30.0444", script);
        Assert.Contains("31.2001", script);
    }

    [Fact]
    public void TheRoleCeilingMigrationAddsTheCeilingsAndTheRequiredLevel()
    {
        using var context = NewContext();

        var script = context.GetService<IMigrator>().GenerateScript(
            options: MigrationsSqlGenerationOptions.Idempotent);

        Assert.Contains("ALTER TABLE [Roles] ADD [ApprovalLevel] int NOT NULL DEFAULT 0", script);
        Assert.Contains("ALTER TABLE [Roles] ADD [MaxDiscountPercent] decimal(18,2) NULL", script);
        Assert.Contains("ALTER TABLE [Roles] ADD [MaxOrderTotal] decimal(18,2) NULL", script);
        Assert.Contains("ALTER TABLE [ApprovalRequests] ADD [RequiredApprovalLevel] int NOT NULL DEFAULT 0", script);
        // The confirmed defaults are applied to roles that already exist, so an upgraded database does not
        // come up with an empty ladder and no ceilings.
        Assert.Contains("UPDATE [Roles] SET", script);
        Assert.Contains("[MaxOrderTotal] = 50000", script);
        Assert.Contains("[MaxDiscountPercent] = 5", script);
    }


    [Fact]
    public void TheMigrationScriptCreatesRowVersionsCheckConstraintsAndFilteredIndexes()
    {
        using var context = NewContext();

        var script = context.GetService<IMigrator>().GenerateScript(
            options: MigrationsSqlGenerationOptions.Idempotent);

        Assert.Contains("[__EFMigrationsHistory]", script);
        Assert.Contains("[RowVersion] rowversion NOT NULL", script);
        Assert.Contains("CK_StockItems_Quantity", script);
        Assert.Contains("CK_Products_Prices", script);
        Assert.Contains("CK_Orders_Total", script);
        Assert.Contains("IX_StockItems_ProductId_WarehouseId", script);
        Assert.Contains("WHERE [IsDeleted] = 0", script);
        Assert.Contains("CREATE TABLE [Orders]", script);
        Assert.Contains("CREATE TABLE [Payments]", script);
        Assert.Contains("CREATE TABLE [AuditLogs]", script);
    }

    [Fact]
    public void TheModelHasNotDriftedFromTheMigrationSnapshot()
    {
        using var context = NewContext();

        var assembly = context.GetService<IMigrationsAssembly>();
        Assert.NotNull(assembly.ModelSnapshot);

        IModel snapshot = assembly.ModelSnapshot!.Model;
        if (snapshot is IMutableModel mutable) snapshot = mutable.FinalizeModel();
        snapshot = context.GetService<IModelRuntimeInitializer>().Initialize(snapshot, designTime: true);

        var current = context.GetService<IDesignTimeModel>().Model;
        var differ = context.GetService<IMigrationsModelDiffer>();

        Assert.False(differ.HasDifferences(snapshot.GetRelationalModel(), current.GetRelationalModel()),
            "The entity model changed since InitialCreate; add a migration so the database schema follows the code.");
    }

    [Fact]
    public void RowVersionIsAConcurrencyTokenOnlyOnSqlServer()
    {
        using var context = NewContext();
        var property = context.Model.FindEntityType(typeof(Erp.Domain.Entities.StockItem))!
            .FindProperty(nameof(Erp.Domain.Entities.StockItem.RowVersion))!;

        Assert.True(property.IsConcurrencyToken);
        Assert.Equal("rowversion", property.GetColumnType());
    }

    // ---- findings 02 and 03, as the database sees them ------------------------------------------

    [Fact]
    public void TheMigrationCreatesTheOrderNumberSequence()
    {
        using var context = NewContext();

        var script = context.GetService<IMigrator>().GenerateScript(
            options: MigrationsSqlGenerationOptions.Idempotent);

        Assert.Contains("CREATE SEQUENCE [OrderNumbers]", script);
        Assert.Contains("INCREMENT BY 1", script);

        // Numbers already issued must not be handed out again: the sequence is advanced past the highest
        // existing number in the same migration.
        Assert.Contains("ALTER SEQUENCE [OrderNumbers] RESTART WITH", script);
        Assert.Contains("FROM [Orders]", script);
    }

    [Fact]
    public void TheModelDefinesTheOrderNumberSequence()
    {
        using var context = NewContext();

        var sequence = context.Model.GetSequences()
            .SingleOrDefault(s => s.Name == Erp.Infrastructure.Persistence.OrderNumberGenerator.SequenceName);

        Assert.NotNull(sequence);
        Assert.Equal(1, sequence!.StartValue);
        Assert.Equal(1, sequence.IncrementBy);
    }

    [Fact]
    public void ApprovalRequestsCarryARowVersion()
    {
        using var context = NewContext();

        var property = context.Model.FindEntityType(typeof(Erp.Domain.Entities.ApprovalRequest))!
            .FindProperty(nameof(Erp.Domain.Entities.ApprovalRequest.RowVersion))!;

        Assert.True(property.IsConcurrencyToken);
        Assert.Equal("rowversion", property.GetColumnType());
    }

    [Fact]
    public void TheMigrationAddsTheRowVersionColumnToApprovalRequests()
    {
        using var context = NewContext();

        var script = context.GetService<IMigrator>().GenerateScript(
            options: MigrationsSqlGenerationOptions.Idempotent);

        Assert.Contains("ALTER TABLE [ApprovalRequests] ADD [RowVersion] rowversion NOT NULL", script);
    }

    [Fact]
    public void TheInMemoryProviderKeepsWorkingWithoutASchema()
    {
        // The Development path must keep starting with nothing installed; if this ever needs a
        // migration the API can no longer run without a database.
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"erp-model-{Guid.NewGuid():N}")
            .Options;

        using var context = new AppDbContext(options, new NoUser(), TimeProvider.System);
        context.Database.EnsureCreated();

        Assert.False(context.Database.IsRelational());
        Assert.Equal(0, context.Products.Count());
    }
}
