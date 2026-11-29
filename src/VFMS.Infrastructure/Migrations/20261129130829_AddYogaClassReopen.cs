using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VFMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddYogaClassReopen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "OriginalClassId",
                table: "YogaClasses",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_YogaClasses_OriginalClassId",
                table: "YogaClasses",
                column: "OriginalClassId");

            migrationBuilder.AddForeignKey(
                name: "FK_YogaClasses_YogaClasses_OriginalClassId",
                table: "YogaClasses",
                column: "OriginalClassId",
                principalTable: "YogaClasses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_YogaClasses_YogaClasses_OriginalClassId",
                table: "YogaClasses");

            migrationBuilder.DropIndex(
                name: "IX_YogaClasses_OriginalClassId",
                table: "YogaClasses");

            migrationBuilder.DropColumn(
                name: "OriginalClassId",
                table: "YogaClasses");
        }
    }
}
