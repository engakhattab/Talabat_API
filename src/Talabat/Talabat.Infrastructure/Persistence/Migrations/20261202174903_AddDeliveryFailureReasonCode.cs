using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Talabat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDeliveryFailureReasonCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FailureReasonCode",
                table: "Deliveries",
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Deliveries_FailureReasonCode",
                table: "Deliveries",
                sql: "[FailureReasonCode] IS NULL OR [FailureReasonCode] IN (13, 14, 15, 16)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Deliveries_FailureReasonCode",
                table: "Deliveries");

            migrationBuilder.DropColumn(
                name: "FailureReasonCode",
                table: "Deliveries");
        }
    }
}
