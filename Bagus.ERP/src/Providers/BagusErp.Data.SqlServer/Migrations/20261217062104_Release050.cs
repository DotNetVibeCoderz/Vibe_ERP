using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BagusErp.Data.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class Release050 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DeferMonths",
                table: "sales_returns_lines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "sales_returns",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeferMonths",
                table: "sales_orders_lines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "sales_orders",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeferMonths",
                table: "sales_invoices_lines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "sales_invoices",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeferMonths",
                table: "rfqs_lines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "rfqs",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeferMonths",
                table: "quotations_lines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "quotations",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeferMonths",
                table: "purchase_returns_lines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "purchase_returns",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeferMonths",
                table: "purchase_orders_lines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "purchase_orders",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeferMonths",
                table: "purchase_invoices_lines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "purchase_invoices",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "journals_lines",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeferMonths",
                table: "goods_receipts_lines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "goods_receipts",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "employees",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeferMonths",
                table: "deliveries_lines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "deliveries",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeferMonths",
                table: "debit_notes_lines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "debit_notes",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeferMonths",
                table: "credit_notes_lines",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "credit_notes",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "budgets",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RequireCostCenter",
                table: "accounts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "cost_centers",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    ParentId = table.Column<byte[]>(type: "binary(16)", nullable: true),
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
                    table.PrimaryKey("PK_cost_centers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "recurring_documents",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompanyId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    TypeKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    TemplateId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Every = table.Column<int>(type: "int", nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    NextDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Until = table.Column<DateOnly>(type: "date", nullable: true),
                    Post = table.Column<bool>(type: "bit", nullable: false),
                    LastDocumentNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Problem = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    OwnerId = table.Column<byte[]>(type: "binary(16)", nullable: false),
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
                    table.PrimaryKey("PK_recurring_documents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_cost_centers_TenantId_Code",
                table: "cost_centers",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_recurring_documents_TenantId_CompanyId_Code",
                table: "recurring_documents",
                columns: new[] { "TenantId", "CompanyId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cost_centers");

            migrationBuilder.DropTable(
                name: "recurring_documents");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "sales_returns_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "sales_returns");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "sales_orders_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "sales_invoices_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "rfqs_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "rfqs");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "quotations_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "quotations");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "purchase_returns_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "purchase_returns");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "purchase_orders_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "purchase_invoices_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "purchase_invoices");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "journals_lines");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "goods_receipts_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "goods_receipts");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "deliveries_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "debit_notes_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "debit_notes");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "credit_notes_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "credit_notes");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "budgets");

            migrationBuilder.DropColumn(
                name: "RequireCostCenter",
                table: "accounts");
        }
    }
}
