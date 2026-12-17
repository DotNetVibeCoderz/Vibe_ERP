using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BagusErp.Data.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class Release040 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "work_orders_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "NeededBy",
                table: "work_orders",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "work_orders",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryRate",
                table: "tax_rules_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "NoTaxIdSurcharge",
                table: "tax_rules_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AlterColumn<string>(
                name: "TransactionCode",
                table: "tax_rules",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(8)",
                oldMaxLength: 8,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "stock_transfers_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AdjustedQty",
                table: "stock_moves",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<byte[]>(
                name: "AdjustsMoveId",
                table: "stock_moves",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "stock_moves",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "stock_counts_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "sales_returns_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "sales_returns_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "sales_orders_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "sales_orders_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "SalesPersonId",
                table: "sales_orders",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "sales_invoices_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "sales_invoices_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "CommissionRunId",
                table: "sales_invoices",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "SalesPersonId",
                table: "sales_invoices",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "rfqs_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "rfqs_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "quotations_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "quotations_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "SalesPersonId",
                table: "quotations",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "purchase_returns_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "purchase_returns_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "purchase_orders_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "purchase_orders_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "purchase_invoices_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "purchase_invoices_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "WithholdingBase",
                table: "payments",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "WithholdingCode",
                table: "payments",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "GroupCompanyId",
                table: "partners",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ReverseOn",
                table: "journals",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TrackSerial",
                table: "items",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "goods_receipts_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "goods_receipts_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxId",
                table: "employees",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "deliveries_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "deliveries_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "SalesPersonId",
                table: "deliveries",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "debit_notes_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "debit_notes_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "credit_notes_lines",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "credit_notes_lines",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "CommissionRunId",
                table: "credit_notes",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "SalesPersonId",
                table: "credit_notes",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "commission_runs",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Until = table.Column<DateOnly>(type: "date", nullable: true),
                    SalesPersonId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Total = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    TenantId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false),
                    CustomData = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CompanyId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    DocNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    BranchId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedByUserId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    PostedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PostedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancelReason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SourceType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    SourceId = table.Column<byte[]>(type: "binary(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_commission_runs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "fx_revaluations",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Difference = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    TenantId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false),
                    CustomData = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CompanyId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    DocNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    BranchId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedByUserId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    PostedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PostedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancelReason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SourceType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    SourceId = table.Column<byte[]>(type: "binary(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fx_revaluations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "landed_costs",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    ReceiptId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    ShareBy = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Total = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    ToStock = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    TenantId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false),
                    CustomData = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CompanyId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    DocNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    BranchId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedByUserId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    PostedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PostedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancelReason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SourceType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    SourceId = table.Column<byte[]>(type: "binary(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_landed_costs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "print_templates",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    TypeKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Paper = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    Content = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_print_templates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "sales_people",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    UserName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    RatePct = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Basis = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    PartnerId = table.Column<byte[]>(type: "binary(16)", nullable: true),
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
                    table.PrimaryKey("PK_sales_people", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "saved_views",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    TypeKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    UserId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    State = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<byte[]>(type: "binary(16)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_saved_views", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "serial_numbers",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompanyId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Serial = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ItemId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    WarehouseId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    ReceivedNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ReceivedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    LastNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    LastOn = table.Column<DateOnly>(type: "date", nullable: false),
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
                    table.PrimaryKey("PK_serial_numbers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "withholding_slips",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompanyId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Issued = table.Column<bool>(type: "bit", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    PartnerId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    TaxCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ObjectCode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    Base = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Tax = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    PaymentNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    OfficialNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    PaymentId = table.Column<byte[]>(type: "binary(16)", nullable: false),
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
                    table.PrimaryKey("PK_withholding_slips", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "commission_runs_lines",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    SalesPersonId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    SourceId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    DocumentNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Base = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    RatePct = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    DocumentId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_commission_runs_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_commission_runs_lines_commission_runs_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "commission_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "fx_revaluations_lines",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    AccountId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    ForeignAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    BookValue = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    NewValue = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Difference = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    DocumentId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fx_revaluations_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_fx_revaluations_lines_fx_revaluations_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "fx_revaluations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "landed_costs_lines",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    AccountId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    DocumentId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_landed_costs_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_landed_costs_lines_landed_costs_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "landed_costs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_commission_runs_SourceId",
                table: "commission_runs",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_commission_runs_TenantId_CompanyId_DocNo",
                table: "commission_runs",
                columns: new[] { "TenantId", "CompanyId", "DocNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_commission_runs_TenantId_CompanyId_Status_Date",
                table: "commission_runs",
                columns: new[] { "TenantId", "CompanyId", "Status", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_commission_runs_lines_DocumentId",
                table: "commission_runs_lines",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_fx_revaluations_SourceId",
                table: "fx_revaluations",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_fx_revaluations_TenantId_CompanyId_DocNo",
                table: "fx_revaluations",
                columns: new[] { "TenantId", "CompanyId", "DocNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_fx_revaluations_TenantId_CompanyId_Status_Date",
                table: "fx_revaluations",
                columns: new[] { "TenantId", "CompanyId", "Status", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_fx_revaluations_lines_DocumentId",
                table: "fx_revaluations_lines",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_landed_costs_SourceId",
                table: "landed_costs",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_landed_costs_TenantId_CompanyId_DocNo",
                table: "landed_costs",
                columns: new[] { "TenantId", "CompanyId", "DocNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_landed_costs_TenantId_CompanyId_Status_Date",
                table: "landed_costs",
                columns: new[] { "TenantId", "CompanyId", "Status", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_landed_costs_lines_DocumentId",
                table: "landed_costs_lines",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_print_templates_TenantId_Code",
                table: "print_templates",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sales_people_TenantId_Code",
                table: "sales_people",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_saved_views_TenantId_TypeKey_UserId",
                table: "saved_views",
                columns: new[] { "TenantId", "TypeKey", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_serial_numbers_TenantId_CompanyId_Code",
                table: "serial_numbers",
                columns: new[] { "TenantId", "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_serial_numbers_TenantId_ItemId_Serial",
                table: "serial_numbers",
                columns: new[] { "TenantId", "ItemId", "Serial" });

            migrationBuilder.CreateIndex(
                name: "IX_withholding_slips_PaymentId",
                table: "withholding_slips",
                column: "PaymentId");

            migrationBuilder.CreateIndex(
                name: "IX_withholding_slips_TenantId_CompanyId_Code",
                table: "withholding_slips",
                columns: new[] { "TenantId", "CompanyId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "commission_runs_lines");

            migrationBuilder.DropTable(
                name: "fx_revaluations_lines");

            migrationBuilder.DropTable(
                name: "landed_costs_lines");

            migrationBuilder.DropTable(
                name: "print_templates");

            migrationBuilder.DropTable(
                name: "sales_people");

            migrationBuilder.DropTable(
                name: "saved_views");

            migrationBuilder.DropTable(
                name: "serial_numbers");

            migrationBuilder.DropTable(
                name: "withholding_slips");

            migrationBuilder.DropTable(
                name: "commission_runs");

            migrationBuilder.DropTable(
                name: "fx_revaluations");

            migrationBuilder.DropTable(
                name: "landed_costs");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "work_orders_lines");

            migrationBuilder.DropColumn(
                name: "NeededBy",
                table: "work_orders");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "work_orders");

            migrationBuilder.DropColumn(
                name: "LuxuryRate",
                table: "tax_rules_lines");

            migrationBuilder.DropColumn(
                name: "NoTaxIdSurcharge",
                table: "tax_rules_lines");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "stock_transfers_lines");

            migrationBuilder.DropColumn(
                name: "AdjustedQty",
                table: "stock_moves");

            migrationBuilder.DropColumn(
                name: "AdjustsMoveId",
                table: "stock_moves");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "stock_moves");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "stock_counts_lines");

            migrationBuilder.DropColumn(
                name: "LuxuryTax",
                table: "sales_returns_lines");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "sales_returns_lines");

            migrationBuilder.DropColumn(
                name: "LuxuryTax",
                table: "sales_orders_lines");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "sales_orders_lines");

            migrationBuilder.DropColumn(
                name: "SalesPersonId",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "LuxuryTax",
                table: "sales_invoices_lines");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "sales_invoices_lines");

            migrationBuilder.DropColumn(
                name: "CommissionRunId",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "SalesPersonId",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "LuxuryTax",
                table: "rfqs_lines");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "rfqs_lines");

            migrationBuilder.DropColumn(
                name: "LuxuryTax",
                table: "quotations_lines");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "quotations_lines");

            migrationBuilder.DropColumn(
                name: "SalesPersonId",
                table: "quotations");

            migrationBuilder.DropColumn(
                name: "LuxuryTax",
                table: "purchase_returns_lines");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "purchase_returns_lines");

            migrationBuilder.DropColumn(
                name: "LuxuryTax",
                table: "purchase_orders_lines");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "purchase_orders_lines");

            migrationBuilder.DropColumn(
                name: "LuxuryTax",
                table: "purchase_invoices_lines");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "purchase_invoices_lines");

            migrationBuilder.DropColumn(
                name: "WithholdingBase",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "WithholdingCode",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "GroupCompanyId",
                table: "partners");

            migrationBuilder.DropColumn(
                name: "ReverseOn",
                table: "journals");

            migrationBuilder.DropColumn(
                name: "TrackSerial",
                table: "items");

            migrationBuilder.DropColumn(
                name: "LuxuryTax",
                table: "goods_receipts_lines");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "goods_receipts_lines");

            migrationBuilder.DropColumn(
                name: "TaxId",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "LuxuryTax",
                table: "deliveries_lines");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "deliveries_lines");

            migrationBuilder.DropColumn(
                name: "SalesPersonId",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "LuxuryTax",
                table: "debit_notes_lines");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "debit_notes_lines");

            migrationBuilder.DropColumn(
                name: "LuxuryTax",
                table: "credit_notes_lines");

            migrationBuilder.DropColumn(
                name: "Serials",
                table: "credit_notes_lines");

            migrationBuilder.DropColumn(
                name: "CommissionRunId",
                table: "credit_notes");

            migrationBuilder.DropColumn(
                name: "SalesPersonId",
                table: "credit_notes");

            migrationBuilder.AlterColumn<string>(
                name: "TransactionCode",
                table: "tax_rules",
                type: "nvarchar(8)",
                maxLength: 8,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(16)",
                oldMaxLength: 16,
                oldNullable: true);
        }
    }
}
