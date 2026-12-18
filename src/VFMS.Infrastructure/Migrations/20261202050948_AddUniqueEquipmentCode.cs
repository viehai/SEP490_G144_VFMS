using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VFMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddUniqueEquipmentCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A blank code means "no code"; store it as NULL so the unique index ignores it.
            migrationBuilder.Sql("UPDATE [Equipments] SET [EquipmentCode] = NULL WHERE LTRIM(RTRIM([EquipmentCode])) = N''");

            migrationBuilder.AlterColumn<string>(
                name: "EquipmentCode",
                table: "Equipments",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Equipments_EquipmentCode",
                table: "Equipments",
                column: "EquipmentCode",
                unique: true,
                filter: "[EquipmentCode] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Equipments_EquipmentCode",
                table: "Equipments");

            migrationBuilder.AlterColumn<string>(
                name: "EquipmentCode",
                table: "Equipments",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldNullable: true);
        }
    }
}
