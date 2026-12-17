using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BagusErp.Data.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class Release070 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DropShipOrderId",
                table: "purchase_orders",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShipTo",
                table: "purchase_orders",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DropShip",
                table: "deliveries",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DropShipOrderId",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "ShipTo",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "DropShip",
                table: "deliveries");
        }
    }
}
