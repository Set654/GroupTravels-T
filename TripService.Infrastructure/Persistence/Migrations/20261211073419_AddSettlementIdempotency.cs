using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TripService.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSettlementIdempotency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "idempotency_key",
                table: "logs",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_logs_debt_settled_idempotency",
                table: "logs",
                columns: new[] { "trip_id", "user_id", "idempotency_key" },
                unique: true,
                filter: "action_type = 'DebtSettled' AND idempotency_key IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_logs_keyed_debt_settled",
                table: "logs",
                sql: "action_type <> 'DebtSettled' OR idempotency_key IS NULL OR (user_id IS NOT NULL AND amount IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_logs_debt_settled_idempotency",
                table: "logs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_logs_keyed_debt_settled",
                table: "logs");

            migrationBuilder.DropColumn(
                name: "idempotency_key",
                table: "logs");
        }
    }
}
