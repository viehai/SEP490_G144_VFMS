using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VFMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPTFreezeSupportingDocument : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "SupportingDocumentContent",
                table: "PTFreezes",
                type: "varbinary(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupportingDocumentContentType",
                table: "PTFreezes",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupportingDocumentFileName",
                table: "PTFreezes",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "SupportingDocumentSize",
                table: "PTFreezes",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SupportingDocumentContent",
                table: "PTFreezes");

            migrationBuilder.DropColumn(
                name: "SupportingDocumentContentType",
                table: "PTFreezes");

            migrationBuilder.DropColumn(
                name: "SupportingDocumentFileName",
                table: "PTFreezes");

            migrationBuilder.DropColumn(
                name: "SupportingDocumentSize",
                table: "PTFreezes");
        }
    }
}
