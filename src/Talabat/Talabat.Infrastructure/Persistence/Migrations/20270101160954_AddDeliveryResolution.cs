using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Talabat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDeliveryResolution : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ResolutionNote",
                table: "Deliveries",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResolutionOutcome",
                table: "Deliveries",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ResolvedAt",
                table: "Deliveries",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Deliveries_Resolution",
                table: "Deliveries",
                sql: "([ResolutionOutcome] IS NULL AND [ResolutionNote] IS NULL AND [ResolvedAt] IS NULL) OR ([Status] = 8 AND [ResolutionOutcome] IS NOT NULL AND [ResolvedAt] IS NOT NULL AND ([ResolutionOutcome] <> 4 OR [ResolutionNote] IS NOT NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Deliveries_ResolutionOutcome",
                table: "Deliveries",
                sql: "[ResolutionOutcome] IS NULL OR [ResolutionOutcome] IN (1, 2, 3, 4)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Deliveries_Resolution",
                table: "Deliveries");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Deliveries_ResolutionOutcome",
                table: "Deliveries");

            migrationBuilder.DropColumn(
                name: "ResolutionNote",
                table: "Deliveries");

            migrationBuilder.DropColumn(
                name: "ResolutionOutcome",
                table: "Deliveries");

            migrationBuilder.DropColumn(
                name: "ResolvedAt",
                table: "Deliveries");
        }
    }
}
