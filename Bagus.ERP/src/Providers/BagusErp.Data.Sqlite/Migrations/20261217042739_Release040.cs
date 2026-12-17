using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BagusErp.Data.Sqlite.Migrations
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
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "NeededBy",
                table: "work_orders",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "work_orders",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryRate",
                table: "tax_rules_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "NoTaxIdSurcharge",
                table: "tax_rules_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "stock_transfers_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AdjustedQty",
                table: "stock_moves",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "AdjustsMoveId",
                table: "stock_moves",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "stock_moves",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "stock_counts_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "sales_returns_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "sales_returns_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "sales_orders_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "sales_orders_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SalesPersonId",
                table: "sales_orders",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "sales_invoices_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "sales_invoices_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CommissionRunId",
                table: "sales_invoices",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SalesPersonId",
                table: "sales_invoices",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "rfqs_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "rfqs_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "quotations_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "quotations_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SalesPersonId",
                table: "quotations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "purchase_returns_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "purchase_returns_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "purchase_orders_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "purchase_orders_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "purchase_invoices_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "purchase_invoices_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "WithholdingBase",
                table: "payments",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "WithholdingCode",
                table: "payments",
                type: "TEXT",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GroupCompanyId",
                table: "partners",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ReverseOn",
                table: "journals",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TrackSerial",
                table: "items",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "goods_receipts_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "goods_receipts_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxId",
                table: "employees",
                type: "TEXT",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "deliveries_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "deliveries_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SalesPersonId",
                table: "deliveries",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "debit_notes_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "debit_notes_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LuxuryTax",
                table: "credit_notes_lines",
                type: "TEXT",
                precision: 19,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Serials",
                table: "credit_notes_lines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CommissionRunId",
                table: "credit_notes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SalesPersonId",
                table: "credit_notes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "commission_runs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Until = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    SalesPersonId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Total = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    CustomData = table.Column<string>(type: "TEXT", nullable: true),
                    CompanyId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DocNo = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    BranchId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PostedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PostedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CancelReason = table.Column<string>(type: "TEXT", nullable: true),
                    SourceType = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    SourceId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_commission_runs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "fx_revaluations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Difference = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    CustomData = table.Column<string>(type: "TEXT", nullable: true),
                    CompanyId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DocNo = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    BranchId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PostedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PostedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CancelReason = table.Column<string>(type: "TEXT", nullable: true),
                    SourceType = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    SourceId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fx_revaluations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "landed_costs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReceiptId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ShareBy = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Total = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    ToStock = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    CustomData = table.Column<string>(type: "TEXT", nullable: true),
                    CompanyId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DocNo = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    BranchId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PostedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    PostedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CancelReason = table.Column<string>(type: "TEXT", nullable: true),
                    SourceType = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    SourceId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_landed_costs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "print_templates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    TypeKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Paper = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    IsDefault = table.Column<bool>(type: "INTEGER", nullable: false),
                    Content = table.Column<string>(type: "TEXT", nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    CustomData = table.Column<string>(type: "TEXT", nullable: true),
                    Code = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Active = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_print_templates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "sales_people",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    RatePct = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    Basis = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    PartnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    CustomData = table.Column<string>(type: "TEXT", nullable: true),
                    Code = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Active = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sales_people", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "saved_views",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    TypeKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    State = table.Column<string>(type: "TEXT", nullable: false),
                    IsDefault = table.Column<bool>(type: "INTEGER", nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_saved_views", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "serial_numbers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CompanyId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Serial = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ReceivedNo = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ReceivedOn = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    LastNo = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    LastOn = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    CustomData = table.Column<string>(type: "TEXT", nullable: true),
                    Code = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Active = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_serial_numbers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "withholding_slips",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CompanyId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Issued = table.Column<bool>(type: "INTEGER", nullable: false),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    PartnerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxCode = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    ObjectCode = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    Base = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    Rate = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    Tax = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    PaymentNo = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    OfficialNo = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    PaymentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TenantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    UpdatedBy = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    CustomData = table.Column<string>(type: "TEXT", nullable: true),
                    Code = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    Active = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_withholding_slips", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "commission_runs_lines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SalesPersonId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SourceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DocumentNo = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    DocumentDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Base = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    RatePct = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    DocumentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LineNo = table.Column<int>(type: "INTEGER", nullable: false)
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
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    AccountId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 3, nullable: false),
                    ForeignAmount = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    Rate = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    BookValue = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    NewValue = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    Difference = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    DocumentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LineNo = table.Column<int>(type: "INTEGER", nullable: false)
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
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: false),
                    Amount = table.Column<decimal>(type: "TEXT", precision: 19, scale: 4, nullable: false),
                    AccountId = table.Column<Guid>(type: "TEXT", nullable: true),
                    DocumentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LineNo = table.Column<int>(type: "INTEGER", nullable: false)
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
        }
    }
}
