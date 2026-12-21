using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBranchProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "Latitude",
                table: "Branches",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Longitude",
                table: "Branches",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ManagerName",
                table: "Branches",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkingHours",
                table: "Branches",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            // The two branches that already exist get the centre of their own city, so the map has something
            // real to draw instead of an empty canvas. These are city coordinates, not surveyed shopfronts,
            // and a person with the actual address replaces them through the branches screen. A branch that
            // has already been placed keeps what it has: the WHERE clause only fills an empty pair.
            //
            // Plain SQL, no provider-specific functions, so the same statement runs on SQL Server and on the
            // SQLite database the migration test uses.
            migrationBuilder.Sql(@"
UPDATE Branches
SET Latitude = 30.0444, Longitude = 31.2357,
    WorkingHours = COALESCE(WorkingHours, 'Sat-Thu 09:00-18:00')
WHERE Code = 'CAI' AND Latitude IS NULL AND Longitude IS NULL;");

            migrationBuilder.Sql(@"
UPDATE Branches
SET Latitude = 31.2001, Longitude = 29.9187,
    WorkingHours = COALESCE(WorkingHours, 'Sat-Thu 09:00-18:00')
WHERE Code = 'ALX' AND Latitude IS NULL AND Longitude IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Latitude",
                table: "Branches");

            migrationBuilder.DropColumn(
                name: "Longitude",
                table: "Branches");

            migrationBuilder.DropColumn(
                name: "ManagerName",
                table: "Branches");

            migrationBuilder.DropColumn(
                name: "WorkingHours",
                table: "Branches");
        }
    }
}
