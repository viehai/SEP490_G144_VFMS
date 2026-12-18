using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VFMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RemoveGymAnnouncementIsPinned : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_GymAnnouncements_Status_IsPinned_PublishedAt",
                table: "GymAnnouncements");

            migrationBuilder.DropColumn(
                name: "IsPinned",
                table: "GymAnnouncements");

            migrationBuilder.CreateIndex(
                name: "IX_GymAnnouncements_Status_PublishedAt",
                table: "GymAnnouncements",
                columns: new[] { "Status", "PublishedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_GymAnnouncements_Status_PublishedAt",
                table: "GymAnnouncements");

            migrationBuilder.AddColumn<bool>(
                name: "IsPinned",
                table: "GymAnnouncements",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_GymAnnouncements_Status_IsPinned_PublishedAt",
                table: "GymAnnouncements",
                columns: new[] { "Status", "IsPinned", "PublishedAt" });
        }
    }
}
