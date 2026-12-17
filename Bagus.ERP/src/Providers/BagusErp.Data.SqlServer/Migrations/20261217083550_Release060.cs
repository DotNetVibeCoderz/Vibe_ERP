using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BagusErp.Data.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class Release060 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "sales_returns_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "sales_returns_lines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitFactor",
                table: "sales_returns_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "sales_orders_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "sales_orders_lines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitFactor",
                table: "sales_orders_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "sales_invoices_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "sales_invoices_lines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitFactor",
                table: "sales_invoices_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "sales_contracts_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "sales_contracts_lines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitFactor",
                table: "sales_contracts_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "rfqs_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "rfqs_lines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitFactor",
                table: "rfqs_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "quotations_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "quotations_lines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitFactor",
                table: "quotations_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "purchase_returns_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "purchase_returns_lines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitFactor",
                table: "purchase_returns_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "purchase_orders_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "purchase_orders_lines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitFactor",
                table: "purchase_orders_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "purchase_invoices_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "purchase_invoices_lines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitFactor",
                table: "purchase_invoices_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Attributes",
                table: "items",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "TemplateId",
                table: "items",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "goods_receipts_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "goods_receipts_lines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitFactor",
                table: "goods_receipts_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "deliveries_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "deliveries_lines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitFactor",
                table: "deliveries_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "debit_notes_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "debit_notes_lines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitFactor",
                table: "debit_notes_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ExpiresOn",
                table: "credit_notes_lines",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "credit_notes_lines",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitFactor",
                table: "credit_notes_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "batches",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompanyId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    ItemId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    BatchNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ExpiresOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ReceivedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    TenantId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false),
                    CustomData = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Active = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_batches", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "item_units",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    ItemId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Factor = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Barcode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    TenantId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false),
                    CustomData = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Active = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_item_units", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_batches_TenantId_CompanyId_Code",
                table: "batches",
                columns: new[] { "TenantId", "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_item_units_TenantId_Code",
                table: "item_units",
                columns: new[] { "TenantId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "batches");

            migrationBuilder.DropTable(
                name: "item_units");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "sales_returns_lines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "sales_returns_lines");

            migrationBuilder.DropColumn(
                name: "UnitFactor",
                table: "sales_returns_lines");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "sales_orders_lines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "sales_orders_lines");

            migrationBuilder.DropColumn(
                name: "UnitFactor",
                table: "sales_orders_lines");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "sales_invoices_lines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "sales_invoices_lines");

            migrationBuilder.DropColumn(
                name: "UnitFactor",
                table: "sales_invoices_lines");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "sales_contracts_lines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "sales_contracts_lines");

            migrationBuilder.DropColumn(
                name: "UnitFactor",
                table: "sales_contracts_lines");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "rfqs_lines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "rfqs_lines");

            migrationBuilder.DropColumn(
                name: "UnitFactor",
                table: "rfqs_lines");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "quotations_lines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "quotations_lines");

            migrationBuilder.DropColumn(
                name: "UnitFactor",
                table: "quotations_lines");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "purchase_returns_lines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "purchase_returns_lines");

            migrationBuilder.DropColumn(
                name: "UnitFactor",
                table: "purchase_returns_lines");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "purchase_orders_lines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "purchase_orders_lines");

            migrationBuilder.DropColumn(
                name: "UnitFactor",
                table: "purchase_orders_lines");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "purchase_invoices_lines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "purchase_invoices_lines");

            migrationBuilder.DropColumn(
                name: "UnitFactor",
                table: "purchase_invoices_lines");

            migrationBuilder.DropColumn(
                name: "Attributes",
                table: "items");

            migrationBuilder.DropColumn(
                name: "TemplateId",
                table: "items");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "goods_receipts_lines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "goods_receipts_lines");

            migrationBuilder.DropColumn(
                name: "UnitFactor",
                table: "goods_receipts_lines");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "deliveries_lines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "deliveries_lines");

            migrationBuilder.DropColumn(
                name: "UnitFactor",
                table: "deliveries_lines");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "debit_notes_lines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "debit_notes_lines");

            migrationBuilder.DropColumn(
                name: "UnitFactor",
                table: "debit_notes_lines");

            migrationBuilder.DropColumn(
                name: "ExpiresOn",
                table: "credit_notes_lines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "credit_notes_lines");

            migrationBuilder.DropColumn(
                name: "UnitFactor",
                table: "credit_notes_lines");
        }
    }
}
