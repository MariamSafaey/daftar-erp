using System.Reflection;
using Erp.Infrastructure.Persistence.Migrations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Xunit;

namespace Erp.UnitTests.Infrastructure;

/// <summary>
/// The branch-profile migration, read from the migration itself rather than from a copy of it: the columns it
/// adds, and the statements that place the branches which already existed.
///
/// The backfill statements are then executed against a real SQLite table shaped like Branches, because the
/// question that matters is not "is the SQL in the file" but "does it update the two seeded branches and
/// leave every other branch alone". The full migration chain cannot run on SQLite - an earlier migration
/// carries SQL Server syntax - so the SQL Server DDL is pinned separately by SqlServerModelTests, which reads
/// the generated script.
/// </summary>
public class BranchProfileMigrationTests
{
    private static (IReadOnlyList<AddColumnOperation> Columns, IReadOnlyList<SqlOperation> Statements) Operations()
    {
        var migration = new AddBranchProfile();
        var builder = new MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");

        typeof(Migration)
            .GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(migration, new object[] { builder });

        return (
            builder.Operations.OfType<AddColumnOperation>().ToList(),
            builder.Operations.OfType<SqlOperation>().ToList());
    }

    [Fact]
    public void TheMigration_AddsTheFourProfileColumnsToBranches()
    {
        var (columns, _) = Operations();

        Assert.All(columns, column => Assert.Equal("Branches", column.Table));

        var latitude = columns.Single(c => c.Name == "Latitude");
        Assert.Equal(typeof(double), latitude.ClrType);
        Assert.True(latitude.IsNullable);

        var longitude = columns.Single(c => c.Name == "Longitude");
        Assert.Equal(typeof(double), longitude.ClrType);
        Assert.True(longitude.IsNullable);

        var hours = columns.Single(c => c.Name == "WorkingHours");
        Assert.Equal(120, hours.MaxLength);

        var manager = columns.Single(c => c.Name == "ManagerName");
        Assert.Equal(120, manager.MaxLength);
    }

    [Fact]
    public async Task TheBackfill_PlacesTheTwoSeededBranchesAndLeavesEveryOtherBranchAlone()
    {
        var (_, statements) = Operations();
        Assert.Equal(2, statements.Count);

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await using (var create = connection.CreateCommand())
        {
            create.CommandText =
                """
                CREATE TABLE Branches (
                    Id TEXT PRIMARY KEY,
                    Code TEXT NOT NULL,
                    Latitude REAL NULL,
                    Longitude REAL NULL,
                    WorkingHours TEXT NULL);
                INSERT INTO Branches (Id, Code) VALUES ('1', 'CAI'), ('2', 'ALX'), ('3', 'TAN'), ('4', 'CAI2');
                """;
            await create.ExecuteNonQueryAsync();
        }

        foreach (var statement in statements)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = statement.Sql;
            await command.ExecuteNonQueryAsync();
        }

        async Task<(double? Latitude, double? Longitude, string? Hours)> ReadAsync(string code)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT Latitude, Longitude, WorkingHours FROM Branches WHERE Code = $code";
            command.Parameters.AddWithValue("$code", code);

            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());

            return (reader.IsDBNull(0) ? null : reader.GetDouble(0),
                reader.IsDBNull(1) ? null : reader.GetDouble(1),
                reader.IsDBNull(2) ? null : reader.GetString(2));
        }

        var cairo = await ReadAsync("CAI");
        Assert.Equal(30.0444, cairo.Latitude!.Value, 4);
        Assert.Equal(31.2357, cairo.Longitude!.Value, 4);
        Assert.Equal("Sat-Thu 09:00-18:00", cairo.Hours);

        var alexandria = await ReadAsync("ALX");
        Assert.Equal(31.2001, alexandria.Latitude!.Value, 4);
        Assert.Equal(29.9187, alexandria.Longitude!.Value, 4);

        // A branch whose code merely starts the same way is not touched: the match is on the whole code.
        var untouched = await ReadAsync("CAI2");
        Assert.Null(untouched.Latitude);
        Assert.Null(untouched.Longitude);

        var unrelated = await ReadAsync("TAN");
        Assert.Null(unrelated.Latitude);
    }

    [Fact]
    public async Task TheBackfill_DoesNotMoveABranchThatWasAlreadyPlaced()
    {
        var (_, statements) = Operations();

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await using (var create = connection.CreateCommand())
        {
            create.CommandText =
                """
                CREATE TABLE Branches (Id TEXT PRIMARY KEY, Code TEXT NOT NULL, Latitude REAL NULL, Longitude REAL NULL, WorkingHours TEXT NULL);
                INSERT INTO Branches (Id, Code, Latitude, Longitude, WorkingHours)
                VALUES ('1', 'CAI', 30.1, 31.3, '24 hours');
                """;
            await create.ExecuteNonQueryAsync();
        }

        foreach (var statement in statements)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = statement.Sql;
            await command.ExecuteNonQueryAsync();
        }

        await using var read = connection.CreateCommand();
        read.CommandText = "SELECT Latitude, Longitude, WorkingHours FROM Branches WHERE Code = 'CAI'";
        await using var reader = await read.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());

        Assert.Equal(30.1, reader.GetDouble(0), 4);
        Assert.Equal(31.3, reader.GetDouble(1), 4);
        Assert.Equal("24 hours", reader.GetString(2));
    }
}
