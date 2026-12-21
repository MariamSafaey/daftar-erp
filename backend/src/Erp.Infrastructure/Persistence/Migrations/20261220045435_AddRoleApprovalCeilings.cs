using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRoleApprovalCeilings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ApprovalLevel",
                table: "Roles",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "MaxDiscountPercent",
                table: "Roles",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MaxOrderTotal",
                table: "Roles",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RequiredApprovalLevel",
                table: "ApprovalRequests",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // A database that already exists holds the seeded roles, and the seeder only writes a ceiling
            // when it creates a role. So the company's confirmed ceilings are applied here, once, to the
            // rows that are already there: salesperson 5% and 5,000, branch manager 15% and 50,000, and
            // the general manager at the top with no ceiling. A role an administrator has renamed does not
            // match and keeps whatever it has; the roles screen owns these numbers from here on.
            migrationBuilder.Sql(
                "UPDATE [Roles] SET [ApprovalLevel] = 10, [MaxDiscountPercent] = 5, [MaxOrderTotal] = 5000 " +
                "WHERE [Name] = N'SalesAgent' AND [IsDeleted] = 0;");

            migrationBuilder.Sql(
                "UPDATE [Roles] SET [ApprovalLevel] = 20, [MaxDiscountPercent] = 15, [MaxOrderTotal] = 50000 " +
                "WHERE [Name] = N'BranchManager' AND [IsDeleted] = 0;");

            migrationBuilder.Sql(
                "UPDATE [Roles] SET [ApprovalLevel] = 30, [MaxDiscountPercent] = NULL, [MaxOrderTotal] = NULL " +
                "WHERE [Name] = N'GeneralManager' AND [IsDeleted] = 0;");

            migrationBuilder.Sql(
                "UPDATE [Roles] SET [ApprovalLevel] = 40, [MaxDiscountPercent] = NULL, [MaxOrderTotal] = NULL " +
                "WHERE [Name] IN (N'Admin', N'SuperAdmin') AND [IsDeleted] = 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ApprovalLevel",
                table: "Roles");

            migrationBuilder.DropColumn(
                name: "MaxDiscountPercent",
                table: "Roles");

            migrationBuilder.DropColumn(
                name: "MaxOrderTotal",
                table: "Roles");

            migrationBuilder.DropColumn(
                name: "RequiredApprovalLevel",
                table: "ApprovalRequests");
        }
    }
}
