using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VFMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddGymAnnouncementDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "GymAnnouncements",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "News");

            migrationBuilder.AddColumn<string>(
                name: "ImageUrl",
                table: "GymAnnouncements",
                type: "nvarchar(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PublishedAt",
                table: "GymAnnouncements",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "GymAnnouncements",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Published");

            migrationBuilder.AddColumn<string>(
                name: "TargetAudience",
                table: "GymAnnouncements",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Everyone");

            // Rows created before these columns existed keep their meaning: publication date = creation date, IsActive = 0 means archived, no expiry or a past expiry means expired (GBR-22).
            migrationBuilder.Sql("UPDATE GymAnnouncements SET PublishedAt = CreatedAt, Status = CASE WHEN IsActive = 0 THEN 'Archived' WHEN ExpiresAt IS NULL OR ExpiresAt <= SYSUTCDATETIME() THEN 'Expired' ELSE 'Published' END");

            migrationBuilder.CreateIndex(
                name: "IX_GymAnnouncements_Status_IsPinned_PublishedAt",
                table: "GymAnnouncements",
                columns: new[] { "Status", "IsPinned", "PublishedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_GymAnnouncements_Status_IsPinned_PublishedAt",
                table: "GymAnnouncements");

            migrationBuilder.DropColumn(
                name: "Category",
                table: "GymAnnouncements");

            migrationBuilder.DropColumn(
                name: "ImageUrl",
                table: "GymAnnouncements");

            migrationBuilder.DropColumn(
                name: "PublishedAt",
                table: "GymAnnouncements");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "GymAnnouncements");

            migrationBuilder.DropColumn(
                name: "TargetAudience",
                table: "GymAnnouncements");
        }
    }
}
