using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BagusErp.Data.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class Release070 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "MaterialsWarehouseId",
                table: "work_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SubcontractFee",
                table: "work_orders",
                type: "numeric(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "SubcontractorId",
                table: "work_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DropShipOrderId",
                table: "purchase_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShipTo",
                table: "purchase_orders",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DropShip",
                table: "deliveries",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaterialsWarehouseId",
                table: "work_orders");

            migrationBuilder.DropColumn(
                name: "SubcontractFee",
                table: "work_orders");

            migrationBuilder.DropColumn(
                name: "SubcontractorId",
                table: "work_orders");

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
