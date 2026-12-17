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

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "sales_returns",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PaymentTermId",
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
                name: "ContractId",
                table: "sales_orders",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "sales_orders",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "sales_orders",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PaymentTermId",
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

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "sales_invoices",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PaymentTermId",
                table: "sales_invoices",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "ShiftId",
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

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "rfqs",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PaymentTermId",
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

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "quotations",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PaymentTermId",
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

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "purchase_returns",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PaymentTermId",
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

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "purchase_orders",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PaymentTermId",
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

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "purchase_invoices",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PaymentTermId",
                table: "purchase_invoices",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankAccountName",
                table: "partners",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankAccountNo",
                table: "partners",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankName",
                table: "partners",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PaymentTermId",
                table: "partners",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SendReminders",
                table: "partners",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "TerritoryId",
                table: "partners",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "RemindedOn",
                table: "open_items",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReminderLevel",
                table: "open_items",
                type: "int",
                nullable: false,
                defaultValue: 0);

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

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "goods_receipts",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PaymentTermId",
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

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "deliveries",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PaymentTermId",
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

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "debit_notes",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PaymentTermId",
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

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "credit_notes",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "PaymentTermId",
                table: "credit_notes",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "CostCenterId",
                table: "budgets",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "RuleId",
                table: "bank_statements_lines",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RequireCostCenter",
                table: "accounts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "bank_guarantees",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    BankId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    BeneficiaryId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    Until = table.Column<DateOnly>(type: "date", nullable: false),
                    Margin = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Purpose = table.Column<string>(type: "nvarchar(max)", nullable: true),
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
                    table.PrimaryKey("PK_bank_guarantees", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "bank_rules",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Contains = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Direction = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    AccountId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CostCenterId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    BankAccountId = table.Column<byte[]>(type: "binary(16)", nullable: true),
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
                    table.PrimaryKey("PK_bank_rules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "cash_advances",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    EmployeeId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Purpose = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    CashAccountId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Settled = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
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
                    table.PrimaryKey("PK_cash_advances", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "cashier_shifts",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CashAccountId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Opening = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Counted = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Expected = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Difference = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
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
                    table.PrimaryKey("PK_cashier_shifts", x => x.Id);
                });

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
                name: "expense_claims",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    EmployeeId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    AdvanceId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    CashAccountId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Total = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    FromAdvance = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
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
                    table.PrimaryKey("PK_expense_claims", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "items_lines",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    PartId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Qty = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    DocumentId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_items_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_items_lines_items_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "loans",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    LenderId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Principal = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    RatePct = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Months = table.Column<int>(type: "int", nullable: false),
                    Method = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    BankAccountId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Outstanding = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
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
                    table.PrimaryKey("PK_loans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "payment_requests",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    OpenItemId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    AccountId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Gateway = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Link = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    Paid = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    PaymentNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Token = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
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
                    table.PrimaryKey("PK_payment_requests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "payment_terms",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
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
                    table.PrimaryKey("PK_payment_terms", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "promotions",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    DiscountPct = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    ItemId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Category = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    MinQty = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    From = table.Column<DateOnly>(type: "date", nullable: true),
                    To = table.Column<DateOnly>(type: "date", nullable: true),
                    CouponCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    MaxUses = table.Column<int>(type: "int", nullable: false),
                    Used = table.Column<int>(type: "int", nullable: false),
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
                    table.PrimaryKey("PK_promotions", x => x.Id);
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

            migrationBuilder.CreateTable(
                name: "sales_contracts",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    SalesPersonId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    ValidUntil = table.Column<DateOnly>(type: "date", nullable: false),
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
                    SourceId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    PartnerId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    PaymentTermId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    ExchangeRate = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    WarehouseId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Reference = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    CostCenterId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    CouponCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    Subtotal = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    TaxTotal = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Total = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sales_contracts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "sales_targets",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    SalesPersonId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    TerritoryId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    To = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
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
                    table.PrimaryKey("PK_sales_targets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "shareholders",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    PartnerId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    TaxId = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    Shares = table.Column<long>(type: "bigint", nullable: false),
                    Nominal = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Since = table.Column<DateOnly>(type: "date", nullable: true),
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
                    table.PrimaryKey("PK_shareholders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "territories",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    ParentId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    SalesPersonId = table.Column<byte[]>(type: "binary(16)", nullable: true),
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
                    table.PrimaryKey("PK_territories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "expense_claims_lines",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    SpentOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AccountId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    CostCenterId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    DocumentId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_expense_claims_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_expense_claims_lines_expense_claims_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "expense_claims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "loans_lines",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Due = table.Column<DateOnly>(type: "date", nullable: false),
                    Principal = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Interest = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    PaidWith = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    DocumentId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loans_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_loans_lines_loans_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "payment_terms_lines",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Percent = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Days = table.Column<int>(type: "int", nullable: false),
                    DocumentId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_terms_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_payment_terms_lines_payment_terms_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "payment_terms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sales_contracts_lines",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    ItemId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Qty = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    DiscountPct = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    TaxCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    BatchNo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Serials = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DeferMonths = table.Column<int>(type: "int", nullable: false),
                    LineTotal = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    TaxAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    TaxBase = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    LuxuryTax = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    FulfilledQty = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    InvoicedQty = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    ReturnedQty = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    SourceLineId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    DocumentId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    LineNo = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sales_contracts_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_sales_contracts_lines_sales_contracts_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "sales_contracts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_bank_guarantees_TenantId_Code",
                table: "bank_guarantees",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_bank_rules_TenantId_Code",
                table: "bank_rules",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_cash_advances_SourceId",
                table: "cash_advances",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_cash_advances_TenantId_CompanyId_DocNo",
                table: "cash_advances",
                columns: new[] { "TenantId", "CompanyId", "DocNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_cash_advances_TenantId_CompanyId_Status_Date",
                table: "cash_advances",
                columns: new[] { "TenantId", "CompanyId", "Status", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_cashier_shifts_SourceId",
                table: "cashier_shifts",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_cashier_shifts_TenantId_CompanyId_DocNo",
                table: "cashier_shifts",
                columns: new[] { "TenantId", "CompanyId", "DocNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_cashier_shifts_TenantId_CompanyId_Status_Date",
                table: "cashier_shifts",
                columns: new[] { "TenantId", "CompanyId", "Status", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_cost_centers_TenantId_Code",
                table: "cost_centers",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_expense_claims_SourceId",
                table: "expense_claims",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_expense_claims_TenantId_CompanyId_DocNo",
                table: "expense_claims",
                columns: new[] { "TenantId", "CompanyId", "DocNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_expense_claims_TenantId_CompanyId_Status_Date",
                table: "expense_claims",
                columns: new[] { "TenantId", "CompanyId", "Status", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_expense_claims_lines_DocumentId",
                table: "expense_claims_lines",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_items_lines_DocumentId",
                table: "items_lines",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_loans_SourceId",
                table: "loans",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_loans_TenantId_CompanyId_DocNo",
                table: "loans",
                columns: new[] { "TenantId", "CompanyId", "DocNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_loans_TenantId_CompanyId_Status_Date",
                table: "loans",
                columns: new[] { "TenantId", "CompanyId", "Status", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_loans_lines_DocumentId",
                table: "loans_lines",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_payment_requests_SourceId",
                table: "payment_requests",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_payment_requests_TenantId_CompanyId_DocNo",
                table: "payment_requests",
                columns: new[] { "TenantId", "CompanyId", "DocNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payment_requests_TenantId_CompanyId_Status_Date",
                table: "payment_requests",
                columns: new[] { "TenantId", "CompanyId", "Status", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_payment_terms_TenantId_Code",
                table: "payment_terms",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payment_terms_lines_DocumentId",
                table: "payment_terms_lines",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_promotions_TenantId_Code",
                table: "promotions",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_recurring_documents_TenantId_CompanyId_Code",
                table: "recurring_documents",
                columns: new[] { "TenantId", "CompanyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sales_contracts_SourceId",
                table: "sales_contracts",
                column: "SourceId");

            migrationBuilder.CreateIndex(
                name: "IX_sales_contracts_TenantId_CompanyId_DocNo",
                table: "sales_contracts",
                columns: new[] { "TenantId", "CompanyId", "DocNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sales_contracts_TenantId_CompanyId_Status_Date",
                table: "sales_contracts",
                columns: new[] { "TenantId", "CompanyId", "Status", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_sales_contracts_lines_DocumentId",
                table: "sales_contracts_lines",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_sales_targets_TenantId_Code",
                table: "sales_targets",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_shareholders_TenantId_Code",
                table: "shareholders",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_territories_TenantId_Code",
                table: "territories",
                columns: new[] { "TenantId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bank_guarantees");

            migrationBuilder.DropTable(
                name: "bank_rules");

            migrationBuilder.DropTable(
                name: "cash_advances");

            migrationBuilder.DropTable(
                name: "cashier_shifts");

            migrationBuilder.DropTable(
                name: "cost_centers");

            migrationBuilder.DropTable(
                name: "expense_claims_lines");

            migrationBuilder.DropTable(
                name: "items_lines");

            migrationBuilder.DropTable(
                name: "loans_lines");

            migrationBuilder.DropTable(
                name: "payment_requests");

            migrationBuilder.DropTable(
                name: "payment_terms_lines");

            migrationBuilder.DropTable(
                name: "promotions");

            migrationBuilder.DropTable(
                name: "recurring_documents");

            migrationBuilder.DropTable(
                name: "sales_contracts_lines");

            migrationBuilder.DropTable(
                name: "sales_targets");

            migrationBuilder.DropTable(
                name: "shareholders");

            migrationBuilder.DropTable(
                name: "territories");

            migrationBuilder.DropTable(
                name: "expense_claims");

            migrationBuilder.DropTable(
                name: "loans");

            migrationBuilder.DropTable(
                name: "payment_terms");

            migrationBuilder.DropTable(
                name: "sales_contracts");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "sales_returns_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "sales_returns");

            migrationBuilder.DropColumn(
                name: "CouponCode",
                table: "sales_returns");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
                table: "sales_returns");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "sales_orders_lines");

            migrationBuilder.DropColumn(
                name: "ContractId",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "CouponCode",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "sales_invoices_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "CouponCode",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "ShiftId",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "rfqs_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "rfqs");

            migrationBuilder.DropColumn(
                name: "CouponCode",
                table: "rfqs");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
                table: "rfqs");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "quotations_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "quotations");

            migrationBuilder.DropColumn(
                name: "CouponCode",
                table: "quotations");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
                table: "quotations");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "purchase_returns_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "purchase_returns");

            migrationBuilder.DropColumn(
                name: "CouponCode",
                table: "purchase_returns");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
                table: "purchase_returns");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "purchase_orders_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "CouponCode",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "purchase_invoices_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "purchase_invoices");

            migrationBuilder.DropColumn(
                name: "CouponCode",
                table: "purchase_invoices");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
                table: "purchase_invoices");

            migrationBuilder.DropColumn(
                name: "BankAccountName",
                table: "partners");

            migrationBuilder.DropColumn(
                name: "BankAccountNo",
                table: "partners");

            migrationBuilder.DropColumn(
                name: "BankName",
                table: "partners");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
                table: "partners");

            migrationBuilder.DropColumn(
                name: "SendReminders",
                table: "partners");

            migrationBuilder.DropColumn(
                name: "TerritoryId",
                table: "partners");

            migrationBuilder.DropColumn(
                name: "RemindedOn",
                table: "open_items");

            migrationBuilder.DropColumn(
                name: "ReminderLevel",
                table: "open_items");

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
                name: "CouponCode",
                table: "goods_receipts");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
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
                name: "CouponCode",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
                table: "deliveries");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "debit_notes_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "debit_notes");

            migrationBuilder.DropColumn(
                name: "CouponCode",
                table: "debit_notes");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
                table: "debit_notes");

            migrationBuilder.DropColumn(
                name: "DeferMonths",
                table: "credit_notes_lines");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "credit_notes");

            migrationBuilder.DropColumn(
                name: "CouponCode",
                table: "credit_notes");

            migrationBuilder.DropColumn(
                name: "PaymentTermId",
                table: "credit_notes");

            migrationBuilder.DropColumn(
                name: "CostCenterId",
                table: "budgets");

            migrationBuilder.DropColumn(
                name: "RuleId",
                table: "bank_statements_lines");

            migrationBuilder.DropColumn(
                name: "RequireCostCenter",
                table: "accounts");
        }
    }
}
