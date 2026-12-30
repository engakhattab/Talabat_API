using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Talabat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAvailabilityPeriods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AvailabilityPeriods",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AgentId = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EndedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AvailabilityPeriods", x => x.Id);
                    table.CheckConstraint("CK_AvailabilityPeriods_State", "[State] IN (1, 2, 3, 4)");
                    table.ForeignKey(
                        name: "FK_AvailabilityPeriods_AspNetUsers_AgentId",
                        column: x => x.AgentId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_AvailabilityPeriods_AgentId_Open",
                table: "AvailabilityPeriods",
                column: "AgentId",
                unique: true,
                filter: "[EndedAt] IS NULL");

            // The log starts now: agents already have a state, and it is not known since when. Nobody has been seen
            // yet, so an Available period counts for nothing until the agent's app asks again.
            migrationBuilder.Sql("""
                INSERT INTO [AvailabilityPeriods] ([AgentId], [State], [StartedAt])
                SELECT [Id], [DeliveryAgentStatus], SYSUTCDATETIME()
                FROM [AspNetUsers]
                WHERE [AgentApprovalStatus] = 2 AND [DeliveryAgentStatus] IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AvailabilityPeriods");
        }
    }
}
