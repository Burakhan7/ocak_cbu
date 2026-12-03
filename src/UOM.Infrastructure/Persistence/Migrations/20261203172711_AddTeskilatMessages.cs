using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UOM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTeskilatMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TeskilatThreads",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LowAccountId = table.Column<int>(type: "int", nullable: false),
                    HighAccountId = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeskilatThreads", x => x.Id);
                    table.CheckConstraint("CK_TeskilatThreads_OrderedPair", "[LowAccountId] < [HighAccountId]");
                    table.ForeignKey(
                        name: "FK_TeskilatThreads_TeskilatAccounts_HighAccountId",
                        column: x => x.HighAccountId,
                        principalTable: "TeskilatAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeskilatThreads_TeskilatAccounts_LowAccountId",
                        column: x => x.LowAccountId,
                        principalTable: "TeskilatAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TeskilatMessages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ThreadId = table.Column<int>(type: "int", nullable: false),
                    SenderAccountId = table.Column<int>(type: "int", nullable: false),
                    Body = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeskilatMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeskilatMessages_TeskilatAccounts_SenderAccountId",
                        column: x => x.SenderAccountId,
                        principalTable: "TeskilatAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeskilatMessages_TeskilatThreads_ThreadId",
                        column: x => x.ThreadId,
                        principalTable: "TeskilatThreads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TeskilatMessages_SenderAccountId",
                table: "TeskilatMessages",
                column: "SenderAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_TeskilatMessages_ThreadId",
                table: "TeskilatMessages",
                column: "ThreadId");

            migrationBuilder.CreateIndex(
                name: "IX_TeskilatThreads_HighAccountId",
                table: "TeskilatThreads",
                column: "HighAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_TeskilatThreads_LowAccountId_HighAccountId",
                table: "TeskilatThreads",
                columns: new[] { "LowAccountId", "HighAccountId" },
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TeskilatMessages");

            migrationBuilder.DropTable(
                name: "TeskilatThreads");
        }
    }
}
