using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BagusErp.Data.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class Release030 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "ManagerId",
                table: "users",
                type: "binary(16)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Depth",
                table: "outbox",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "connections",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    BaseUrl = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Auth = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Account = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Secret = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: true),
                    TokenUrl = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Scope = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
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
                    table.PrimaryKey("PK_connections", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "workflow_assignments",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    TaskId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    UserId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Answer = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Comment = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    AnsweredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    From = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    TenantId = table.Column<byte[]>(type: "binary(16)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflow_assignments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "workflow_runs",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompanyId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    WorkflowId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    TriggerId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    TriggerType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Error = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Log = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    UserId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    RecordId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Design = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Stamp = table.Column<int>(type: "int", nullable: false),
                    BusyUntil = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ParentId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Depth = table.Column<int>(type: "int", nullable: false),
                    TenantId = table.Column<byte[]>(type: "binary(16)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflow_runs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "workflow_tasks",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompanyId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    RunId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    WaitId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    WorkflowId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Href = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Choices = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    All = table.Column<bool>(type: "bit", nullable: false),
                    Form = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DueAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RemindEvery = table.Column<int>(type: "int", nullable: true),
                    RemindAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EscalateTo = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    EscalateAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    TenantId = table.Column<byte[]>(type: "binary(16)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflow_tasks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "workflow_waits",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompanyId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    RunId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    DueAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EventType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    MatchField = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    MatchValue = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Port = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    TenantId = table.Column<byte[]>(type: "binary(16)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflow_waits", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "workflows",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    CompanyId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    Trigger = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    EventPattern = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Frequency = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Day = table.Column<int>(type: "int", nullable: false),
                    Hour = table.Column<int>(type: "int", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Filter = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Condition = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Steps = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Draft = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    NextRunAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    HookKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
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
                    table.PrimaryKey("PK_workflows", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_connections_TenantId_Code",
                table: "connections",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_workflow_assignments_TaskId_UserId",
                table: "workflow_assignments",
                columns: new[] { "TaskId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_workflow_assignments_TenantId_UserId_AnsweredAt",
                table: "workflow_assignments",
                columns: new[] { "TenantId", "UserId", "AnsweredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_workflow_runs_ParentId",
                table: "workflow_runs",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_runs_TenantId_RecordId",
                table: "workflow_runs",
                columns: new[] { "TenantId", "RecordId" });

            migrationBuilder.CreateIndex(
                name: "IX_workflow_runs_TenantId_WorkflowId_TriggerId",
                table: "workflow_runs",
                columns: new[] { "TenantId", "WorkflowId", "TriggerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_workflow_tasks_RunId",
                table: "workflow_tasks",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_tasks_TenantId_Status",
                table: "workflow_tasks",
                columns: new[] { "TenantId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_workflow_tasks_WaitId",
                table: "workflow_tasks",
                column: "WaitId");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_waits_DueAt",
                table: "workflow_waits",
                column: "DueAt");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_waits_RunId",
                table: "workflow_waits",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_waits_TenantId_EventType",
                table: "workflow_waits",
                columns: new[] { "TenantId", "EventType" });

            migrationBuilder.CreateIndex(
                name: "IX_workflows_TenantId_CompanyId_Code",
                table: "workflows",
                columns: new[] { "TenantId", "CompanyId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "connections");

            migrationBuilder.DropTable(
                name: "workflow_assignments");

            migrationBuilder.DropTable(
                name: "workflow_runs");

            migrationBuilder.DropTable(
                name: "workflow_tasks");

            migrationBuilder.DropTable(
                name: "workflow_waits");

            migrationBuilder.DropTable(
                name: "workflows");

            migrationBuilder.DropColumn(
                name: "ManagerId",
                table: "users");

            migrationBuilder.DropColumn(
                name: "Depth",
                table: "outbox");
        }
    }
}
