using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UOM.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTeskilatChildAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_TeskilatAccounts_Rank",
                table: "TeskilatAccounts");

            migrationBuilder.AddColumn<int>(
                name: "DistrictId",
                table: "TeskilatAccounts",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeskilatAccounts_DistrictId",
                table: "TeskilatAccounts",
                column: "DistrictId",
                unique: true,
                filter: "[DistrictId] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TeskilatAccounts_Rank",
                table: "TeskilatAccounts",
                sql: "[Rank] IN (N'Parent', N'Child')");

            migrationBuilder.AddForeignKey(
                name: "FK_TeskilatAccounts_Districts_DistrictId",
                table: "TeskilatAccounts",
                column: "DistrictId",
                principalTable: "Districts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TeskilatAccounts_Districts_DistrictId",
                table: "TeskilatAccounts");

            migrationBuilder.DropIndex(
                name: "IX_TeskilatAccounts_DistrictId",
                table: "TeskilatAccounts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TeskilatAccounts_Rank",
                table: "TeskilatAccounts");

            migrationBuilder.DropColumn(
                name: "DistrictId",
                table: "TeskilatAccounts");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TeskilatAccounts_Rank",
                table: "TeskilatAccounts",
                sql: "[Rank] IN (N'Parent')");
        }
    }
}
