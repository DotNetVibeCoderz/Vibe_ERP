using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BagusErp.Data.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class Release070 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "DropShipOrderId",
                table: "purchase_orders",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ShipTo",
                table: "purchase_orders",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DropShip",
                table: "deliveries",
                type: "bit",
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
