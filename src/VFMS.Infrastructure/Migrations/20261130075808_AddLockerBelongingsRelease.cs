using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VFMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddLockerBelongingsRelease : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "BelongingsReleasedAt",
                table: "LockerIncidentLogs",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BelongingsReleasedByUserId",
                table: "LockerIncidentLogs",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BelongingsReleasedAt",
                table: "LockerIncidentLogs");

            migrationBuilder.DropColumn(
                name: "BelongingsReleasedByUserId",
                table: "LockerIncidentLogs");
        }
    }
}
