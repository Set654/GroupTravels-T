using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TripService.Infrastructure.Persistence.Migrations
{
    public partial class AddExpenseReceiptThumbnail : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "receipt_thumbnail",
                table: "expenses",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_expenses_receipt_thumbnail_size",
                table: "expenses",
                sql: "receipt_thumbnail IS NULL OR octet_length(receipt_thumbnail) BETWEEN 1 AND 262144");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_expenses_receipt_thumbnail_size",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "receipt_thumbnail",
                table: "expenses");
        }
    }
}
