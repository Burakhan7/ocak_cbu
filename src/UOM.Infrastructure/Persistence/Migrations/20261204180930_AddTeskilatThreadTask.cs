using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UOM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTeskilatThreadTask : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TeskilatThreads_LowAccountId_HighAccountId",
                table: "TeskilatThreads");

            migrationBuilder.AddColumn<int>(
                name: "TaskId",
                table: "TeskilatThreads",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeskilatThreads_LowAccountId_HighAccountId",
                table: "TeskilatThreads",
                columns: new[] { "LowAccountId", "HighAccountId" },
                unique: true,
                filter: "[TaskId] IS NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TeskilatThreads_TaskId",
                table: "TeskilatThreads",
                column: "TaskId",
                unique: true,
                filter: "[TaskId] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.AddForeignKey(
                name: "FK_TeskilatThreads_TeskilatTasks_TaskId",
                table: "TeskilatThreads",
                column: "TaskId",
                principalTable: "TeskilatTasks",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TeskilatThreads_TeskilatTasks_TaskId",
                table: "TeskilatThreads");

            migrationBuilder.DropIndex(
                name: "IX_TeskilatThreads_LowAccountId_HighAccountId",
                table: "TeskilatThreads");

            migrationBuilder.DropIndex(
                name: "IX_TeskilatThreads_TaskId",
                table: "TeskilatThreads");

            migrationBuilder.DropColumn(
                name: "TaskId",
                table: "TeskilatThreads");

            migrationBuilder.CreateIndex(
                name: "IX_TeskilatThreads_LowAccountId_HighAccountId",
                table: "TeskilatThreads",
                columns: new[] { "LowAccountId", "HighAccountId" },
                unique: true,
                filter: "[IsDeleted] = 0");
        }
    }
}
