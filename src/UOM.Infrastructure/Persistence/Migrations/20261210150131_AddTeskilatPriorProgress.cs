using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UOM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTeskilatPriorProgress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PriorProgress",
                table: "TeskilatTasks",
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_TeskilatTasks_PriorProgress",
                table: "TeskilatTasks",
                sql: "[PriorProgress] IS NULL OR [PriorProgress] IN (0, 1)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_TeskilatTasks_PriorProgress",
                table: "TeskilatTasks");

            migrationBuilder.DropColumn(
                name: "PriorProgress",
                table: "TeskilatTasks");
        }
    }
}
