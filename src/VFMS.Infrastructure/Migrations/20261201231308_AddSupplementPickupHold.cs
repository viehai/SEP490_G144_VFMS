using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VFMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplementPickupHold : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ReadyForPickupAt",
                table: "SupplementOrders",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PickupHoldHours",
                table: "Gyms",
                type: "int",
                nullable: false,
                defaultValue: 48);

            // Orders already waiting at the counter start their hold from their last update.
            migrationBuilder.Sql(
                "UPDATE SupplementOrders SET ReadyForPickupAt = UpdatedAt WHERE OrderStatus = 'ReadyForPickup' AND ReadyForPickupAt IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReadyForPickupAt",
                table: "SupplementOrders");

            migrationBuilder.DropColumn(
                name: "PickupHoldHours",
                table: "Gyms");
        }
    }
}
