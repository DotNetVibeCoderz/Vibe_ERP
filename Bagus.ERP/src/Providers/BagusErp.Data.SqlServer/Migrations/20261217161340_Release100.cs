using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BagusErp.Data.SqlServer.Migrations
{
    /// <inheritdoc />
    public partial class Release100 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ai_document_chunks",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    TypeKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RecordId = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    AttachmentId = table.Column<byte[]>(type: "binary(16)", nullable: true),
                    Title = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Search = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Stamp = table.Column<DateTime>(type: "datetime2", nullable: false),
                    TenantId = table.Column<byte[]>(type: "binary(16)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_document_chunks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "plugin_migrations",
                columns: table => new
                {
                    Id = table.Column<byte[]>(type: "binary(16)", nullable: false),
                    MigrationId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    AppliedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_plugin_migrations", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ai_document_chunks_TenantId_RecordId_AttachmentId",
                table: "ai_document_chunks",
                columns: new[] { "TenantId", "RecordId", "AttachmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_plugin_migrations_MigrationId",
                table: "plugin_migrations",
                column: "MigrationId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ai_document_chunks");

            migrationBuilder.DropTable(
                name: "plugin_migrations");
        }
    }
}
