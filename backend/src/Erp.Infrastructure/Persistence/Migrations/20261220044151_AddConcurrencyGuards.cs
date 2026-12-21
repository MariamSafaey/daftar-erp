using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddConcurrencyGuards : Migration
    {
        /// <summary>
        /// Finding 02 and finding 03.
        ///
        /// The sequence replaces "read the highest order number and add one", which two concurrent writers
        /// both read as the same value. A sequence is incremented by the engine under its own latch, so a
        /// duplicate number is impossible rather than merely unlikely. Numbers already issued are untouched:
        /// the sequence starts at 1, and existing rows keep their numbers. A rolled-back order burns a
        /// number and leaves a gap, which is the correct trade.
        ///
        /// The row version gives ApprovalRequest the database-side half of "decided exactly once". The
        /// Status column is also a concurrency token (configured in GovernanceConfigurations), so the
        /// decision updates zero rows when someone else got there first.
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "OrderNumbers");

            // Existing rows keep the numbers they were issued. The sequence therefore has to start above
            // the highest number already in the table, or the first orders created after this migration
            // would collide with orders placed earlier in the same month.
            //
            // The statement text is built into a variable first: EXEC (...) accepts string literals and
            // variables concatenated, not a CAST() call, so the inline form is a syntax error on SQL Server.
            migrationBuilder.Sql(
                """
                DECLARE @next bigint = 1;

                SELECT @next = ISNULL(MAX(TRY_CAST(RIGHT([OrderNumber], 5) AS bigint)), 0) + 1
                FROM [Orders]
                WHERE [OrderNumber] LIKE 'ORD-%-%';

                IF @next > 1
                BEGIN
                    DECLARE @restart nvarchar(200) = N'ALTER SEQUENCE [OrderNumbers] RESTART WITH ' + CAST(@next AS nvarchar(20));
                    EXEC (@restart);
                END
                """);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "ApprovalRequests",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "ApprovalRequests");

            migrationBuilder.DropSequence(
                name: "OrderNumbers");
        }
    }
}
